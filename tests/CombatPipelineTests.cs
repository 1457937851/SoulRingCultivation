using DouluoDalu;
using System.Linq;
using Xunit;

namespace DouluoDalu.Tests
{
    public sealed class CombatPipelineTests
    {
        [Fact]
        public void ResolveDefenseBeforeShield_AppliesOrder_Parry_8ElemRes_AllRes_IronWall_ThenShieldHp()
        {
            var ledger = new StatusLedger();
            // 铁壁减伤：BlockValueFlat = 1000 -> cut = 1000/(1000+1000) = 50%
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:W02:铁壁:block",
                DisplayName = "格挡值",
                Stat = StatusStat.BlockValueFlat,
                Value = 1000f,
                Duration = 10f
            }, 10f);

            // 全抗状态 20% + 被动全抗 10% = 30%（2026-12-30 新拍板：全抗并入八系同层相加，不再单独乘一层）
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:resall",
                DisplayName = "护体",
                Stat = StatusStat.ResAllPct,
                Value = 20f,
                Duration = 10f
            }, 10f);

            // 护盾池 60 HP
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:shield",
                DisplayName = "魂盾",
                Stat = StatusStat.ShieldHP,
                Value = 60f,
                Duration = 10f,
                ShieldMaxCap = 200f
            }, 10f);

            var packet = new IncomingDamagePacket
            {
                Blunt = 200f,   // 钝抗 40 + 全抗 30 = 70 → 封顶 60 → 200*(1-0.6)=80
                Fire = 100f     // 火抗 80 + 全抗 30 = 110 → 封顶 60 → 100*(1-0.6)=40
            };

            var profile = new PlayerDefenseProfile
            {
                ResBluntPct = 40f,
                ResFirePct = 80f,     // 与全抗同层相加后超 ResCapPct 60 ⇒ 统一封顶到 60%
                PassiveOrBoneResAllPct = 10f,
                ResistCapPct = 60f
            };

            // 2026-12-30 尘拍板：全抗并入八系同层相加（删旧步骤 3 的 ScaleAll 独立乘区）
            // 1. 8 系抗性（含全抗，统一封顶 60%）：Blunt=200*(1-0.6)=80，Fire=100*(1-0.6)=40 ⇒ 总 120
            // 2. 铁壁(正在格挡) 1000/(1000+1000)=50% ⇒ 120*0.5 = 60
            // 3. ShieldHP 吸收 60 HP 中的 60 点 ⇒ 剩余红血 0，护盾剩 0
            // 对照旧口径（全抗独立乘一层）：120*0.7=84 ⇒ *0.5=42（本断言必红）
            var res = CombatPipeline.ResolveIncomingPlayerHit(
                packet,
                ledger,
                profile,
                isBlocking: true,
                now: 11f,
                out bool parried,
                out float counterDmg);

            Assert.False(parried);
            Assert.Equal(0f, counterDmg, 3);
            Assert.Equal(60f, res.PostMitigationDamage, 3);
            Assert.Equal(60f, res.ShieldAbsorbed, 3);
            Assert.Equal(0f, res.FinalHealthDamage, 3);
            Assert.Equal(0f, res.RemainingShield, 3);
        }

        [Fact]
        public void ResolveIncomingPlayerHit_WithParryAndCounterCharge_ConsumesAndZerosDamage_WithoutTouchingShield()
        {
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:W01:格挡:parry",
                Stat = StatusStat.Parry,
                Value = 1f,
                Duration = 10f,
                Charges = 1
            }, 10f);
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:W01:格挡反击:counter",
                Stat = StatusStat.CounterAttack,
                Value = 140f,
                Duration = 10f,
                Charges = 1
            }, 10f);
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:shield",
                Stat = StatusStat.ShieldHP,
                Value = 100f,
                Duration = 10f
            }, 10f);

            var packet = new IncomingDamagePacket { Slash = 300f };
            var res = CombatPipeline.ResolveIncomingPlayerHit(
                packet,
                ledger,
                new PlayerDefenseProfile(),
                isBlocking: true,
                now: 12f,
                out bool parried,
                out float counterDmg);

            Assert.True(parried);
            Assert.Equal(140f, counterDmg, 3);
            Assert.Equal(0f, res.PostMitigationDamage, 3);
            Assert.Equal(0f, res.ShieldAbsorbed, 3);
            Assert.Equal(0f, res.FinalHealthDamage, 3);
            Assert.Equal(100f, res.RemainingShield, 3);
            Assert.False(ledger.HasActiveCharge(StatusStat.Parry, 12f));
            Assert.False(ledger.HasActiveCharge(StatusStat.CounterAttack, 12f));
        }

        [Fact]
        public void ComputeBodyArmor_AppliesFixedOrder_VanillaPlusBeastFlat_ThenStatusPct()
        {
            // (40 vanilla + 25 beastFlat) * (1 + 0.20) = 65 * 1.2 = 78
            float armor = CombatPipeline.ComputeBodyArmor(40f, 25f, 20f);
            Assert.Equal(78f, armor, 3);
        }

        [Fact]
        public void ComputeCooldownWithCdr_EnforcesHardCapAt50Pct()
        {
            Assert.Equal(12f, CombatPipeline.ComputeCooldownWithCdr(20f, 40f), 3);
            Assert.Equal(10f, CombatPipeline.ComputeCooldownWithCdr(20f, 75f), 3);
            Assert.Equal(20f, CombatPipeline.ComputeCooldownWithCdr(20f, -10f), 3);
        }

        [Fact]
        public void ComputeAnimatorSpeed_MultipliesCappedAttackSpeedAndTempoMultiplier()
        {
            // atkSpeedPct = 150 capped at 100 -> 2.0x; tempoMul = 0.5x -> 1.0x
            Assert.Equal(1.0f, CombatPipeline.ComputeAnimatorSpeed(150f, 100f, 0.5f), 3);
            // atkSpeedPct = 50 -> 1.5x; tempoMul = 1.0x -> 1.5x
            Assert.Equal(1.5f, CombatPipeline.ComputeAnimatorSpeed(50f, 100f, 1.0f), 3);
        }

        [Fact]
        public void ComputeAnimatorSpeed_SynthesizesAttackSlowWithBuffsAndTempo()
        {
            // 玩家：+50% 攻速(1.5x) × tempo(1.0x) × 40% 攻速减益(0.6x) = 0.9x
            Assert.Equal(0.9f, CombatPipeline.ComputeAnimatorSpeed(50f, 100f, 1.0f, 40f), 3);
            // 怪物：无攻速增益(1.0x) × 60% 攻速减益(0.4x) = 0.4x；极限 95% 减益 -> 0.05x
            Assert.Equal(0.4f, CombatPipeline.ComputeAnimatorSpeed(0f, 100f, 1.0f, 60f), 3);
            Assert.Equal(0.05f, CombatPipeline.ComputeAnimatorSpeed(0f, 100f, 1.0f, 120f), 3);
        }

        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(0.001f, 0.01f)]
        [InlineData(0.004f, 0.01f)]
        [InlineData(0.25f, 0.25f)]
        [InlineData(0.49f, 0.49f)]
        [InlineData(25.5f, 25.5f)]
        [InlineData(60f, 60f)]
        [InlineData(95f, 95f)]
        [InlineData(130f, 95f)]
        [InlineData(-10f, 0f)]
        public void SlowLevelEncodeDecode_PreservesParameterAndClamps(float inputPct, float expectedPct)
        {
            int level = CombatPipeline.EncodeSlowLevel(inputPct);
            float decoded = CombatPipeline.DecodeSlowPct(level);
            Assert.Equal(expectedPct, decoded, 2);
        }

        [Fact]
        public void EncodeSlowLevel_TinyPositiveValues_NeverEncodeAsZero()
        {
            // 非零极小减速不得编码为 0，否则 SE_DdSlow.SetLevel 会误解释为默认 50%
            float[] tinyPositives = { 0.0001f, 0.001f, 0.004f, 0.01f, 0.1f, 0.49f };
            for (int i = 0; i < tinyPositives.Length; i++)
            {
                int encoded = CombatPipeline.EncodeSlowLevel(tinyPositives[i]);
                Assert.True(encoded >= 1, $"Expected encoded >= 1 for slowPct={tinyPositives[i]}, got {encoded}");
                float decoded = CombatPipeline.DecodeSlowPct(encoded);
                Assert.InRange(decoded, 0.01f, 0.5f);
            }

            Assert.Equal(0, CombatPipeline.EncodeSlowLevel(0f));
            Assert.Equal(0, CombatPipeline.EncodeSlowLevel(-1f));
            Assert.Equal(0, CombatPipeline.EncodeSlowLevel(float.NaN));
        }

        [Fact]
        public void MergeDebuffPctAndExpiry_UsesNetClockAndResetsAfterExpiry()
        {
            // 有效期内：取更强幅度与更长到期时刻（基于统一 NetNow 时钟）
            float nextUntil;
            float merged = CombatPipeline.MergeDebuffPctAndExpiry(30f, 110f, 20f, 5f, 100f, out nextUntil);
            Assert.Equal(30f, merged, 3);
            Assert.Equal(110f, nextUntil, 3);

            float stronger = CombatPipeline.MergeDebuffPctAndExpiry(20f, 105f, 45f, 8f, 100f, out nextUntil);
            Assert.Equal(45f, stronger, 3);
            Assert.Equal(108f, nextUntil, 3);

            // 过期后：旧的 50% 易伤不得复活覆盖新挂的 15%
            float freshAfterExpiry = CombatPipeline.MergeDebuffPctAndExpiry(50f, 105f, 15f, 4f, 120f, out nextUntil);
            Assert.Equal(15f, freshAfterExpiry, 3);
            Assert.Equal(124f, nextUntil, 3);
        }

        [Fact]
        public void SuppressedAttack_DoesNotConsumeNextAttackCharge()
        {
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:W01:剑影步:next",
                Stat = StatusStat.NextAttackPct,
                Value = 80f,
                Duration = 8f,
                Charges = 1
            }, 5f);

            float suppressedBonus = CombatPipeline.EvaluatePlayerAttackMultiplier(
                ledger,
                baseBonusPct: 20f,
                isSuppressed: true,
                now: 6f,
                out float consumedNextPct);

            Assert.Equal(0f, consumedNextPct, 3);
            Assert.Equal(1f, suppressedBonus, 3);
            Assert.True(ledger.HasActiveCharge(StatusStat.NextAttackPct, 6f));

            float validBonus = CombatPipeline.EvaluatePlayerAttackMultiplier(
                ledger,
                baseBonusPct: 20f,
                isSuppressed: false,
                now: 6f,
                out float validConsumedNextPct);

            Assert.Equal(80f, validConsumedNextPct, 3);
            // DamagePct(0) + baseBonus(20) + next(80) = +100% -> 2.0x
            Assert.Equal(2.0f, validBonus, 3);
            Assert.False(ledger.HasActiveCharge(StatusStat.NextAttackPct, 6f));
        }

        [Fact]
        public void DefensePipeline_ConsumesSpecificElementalResistsAndBlockReducePct_UnderCap()
        {
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest { SourceKey = "p:fire", Stat = StatusStat.FireResPct, Value = 40f, Duration = 10f }, 1f);
            ledger.Apply(new StatusRequest { SourceKey = "p:blockred", Stat = StatusStat.BlockReducePct, Value = 25f, Duration = 10f }, 1f);

            var profile = new PlayerDefenseProfile
            {
                ResFirePct = 35f, // 35 + 40 = 75 -> capped at 60%
                ResistCapPct = 60f
            };

            var packet = new IncomingDamagePacket { Fire = 100f };
            var res = CombatPipeline.ResolveIncomingPlayerHit(
                packet,
                ledger,
                profile,
                isBlocking: true,
                now: 2f,
                out bool parried,
                out _);

            Assert.False(parried);
            // Fire: 100 * (1 - 0.60) = 40; BlockReducePct 25%: 40 * (1 - 0.25) = 30
            Assert.Equal(30f, res.PostMitigationDamage, 3);
        }

        [Fact]
        public void CharacterAttributeHelpers_ComputeExpectedMultipliersAndCaps()
        {
            // MaxHealth: 100 * (1 + 20%) * (1 + 10%) + 50 = 100 * 1.2 * 1.1 + 50 = 182
            Assert.Equal(182f, CombatPipeline.ComputePlayerMaxHealth(100f, 20f, 10f, 50f), 3);

            // Fall damage: 80 with 40% reduction = 48; 150% reduction clamps at 0
            Assert.Equal(48f, CombatPipeline.ComputeFallDamage(80f, 40f), 3);
            Assert.Equal(0f, CombatPipeline.ComputeFallDamage(80f, 150f), 3);

            // Stamina cost: 20 with -25% = 15; extreme -99% floors at 0.1x = 2
            Assert.Equal(15f, CombatPipeline.ComputeStaminaCost(20f, -25f), 3);
            Assert.Equal(2f, CombatPipeline.ComputeStaminaCost(20f, -99f), 3);

            // Stamina regen / swim / stagger / knockback / affinity
            Assert.Equal(1.35f, CombatPipeline.ComputeStaminaRegenMultiplier(1.0f, 35f), 3);
            Assert.Equal(2.5f, CombatPipeline.ComputeSwimSpeed(2.0f, 25f), 3);
            Assert.Equal(1.5f, CombatPipeline.ComputeStaggerMultiplier(1.0f, 50f), 3);
            Assert.Equal(60f, CombatPipeline.ComputeKnockbackForce(40f, 50f), 3);
            Assert.Equal(1.3f, CombatPipeline.ComputeAffinityGain(1.0f, 30f), 3);

            // Backstab horizontal dot
            Assert.Equal(1f, CombatPipeline.ComputeHorizontalDot(0f, 1f, 0f, 5f), 3);
            Assert.Equal(-1f, CombatPipeline.ComputeHorizontalDot(0f, 1f, 0f, -5f), 3);
            Assert.Equal(0f, CombatPipeline.ComputeHorizontalDot(0f, 1f, 3f, 0f), 3);
        }

        // ---------------- 批 3 · P1-14：体力消耗乘率常量与 10% 硬下限（不改行为，只显式化） ----------------

        /// <summary>T1：钳制端点与具名常量逐位一致（-90% 恰好 ×0.1；+200% 恰好 ×3）。</summary>
        [Fact]
        public void StaminaCost_ConstantsMatchClamp()
        {
            Assert.Equal(10f, CombatPipeline.ComputeStaminaCost(100f, -90f), 3);
            Assert.Equal(100f * CombatPipeline.StaminaCostMinMultiplier, CombatPipeline.ComputeStaminaCost(100f, -90f), 3);
            Assert.Equal(300f, CombatPipeline.ComputeStaminaCost(100f, 200f), 3);
            Assert.Equal(100f * CombatPipeline.StaminaCostMaxMultiplier, CombatPipeline.ComputeStaminaCost(100f, 200f), 3);

            // 源码锁：钳制端点只能引用具名常量（裸字面 `0.1f, 3f` 计数必须为 0；两常量各定义 1 次）。
            string pipeline = ReadSource("src", "Core", "CombatPipeline.cs");
            Assert.Equal(0, CountOf(pipeline, "0.1f, 3f"));
            Assert.Equal(1, CountOf(pipeline, "public const float StaminaCostMinMultiplier"));
            Assert.Equal(1, CountOf(pipeline, "public const float StaminaCostMaxMultiplier"));
        }

        /// <summary>T2：「静默 10% 下限」——写 -100 / -180 与写 -90 同值（不会免费）。</summary>
        [Fact]
        public void StaminaCost_FloorIsSilent()
        {
            Assert.Equal(2f, CombatPipeline.ComputeStaminaCost(20f, -90f), 3);
            Assert.Equal(2f, CombatPipeline.ComputeStaminaCost(20f, -100f), 3);   // 字面 2 = 20 × 10%（不跟常量走，防常量被改小/改零时用例一起绿）
            Assert.Equal(2f, CombatPipeline.ComputeStaminaCost(20f, -180f), 3);
            Assert.Equal(CombatPipeline.ComputeStaminaCost(20f, -100f), CombatPipeline.ComputeStaminaCost(20f, -180f), 3);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = System.IO.Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray());
            Assert.True(System.IO.File.Exists(path), "找不到源文件：" + path);
            return System.Text.Encoding.UTF8.GetString(System.IO.File.ReadAllBytes(path));
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = System.IO.Path.GetDirectoryName(testFile);
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(dir ?? ".", ".."));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, System.StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        // ---------------- 工单 06（M5）切片 C：减伤独立乘区 + 反伤合计 ----------------

        [Theory]
        [InlineData(0f, 1f)]
        [InlineData(-10f, 1f)]
        [InlineData(30f, 0.7f)]
        [InlineData(50f, 0.5f)]
        [InlineData(80f, 0.5f)]
        [InlineData(200f, 0.5f)]
        public void ComputeDamageTakenMultiplier_ClampsAtFiftyAndIdentityAtZero(float pct, float expected)
        {
            Assert.Equal(expected, CombatPipeline.ComputeDamageTakenMultiplier(pct), 3);
        }

        [Theory]
        [InlineData(0f, 0f, 0f)]
        [InlineData(20f, 0f, 20f)]
        [InlineData(0f, 20f, 20f)]
        [InlineData(20f, 30f, 50f)]
        [InlineData(80f, 80f, 100f)]
        [InlineData(-5f, 20f, 20f)]
        public void CombineReflectPct_SumsNonNegativeAndCapsAtHundred(float passive, float status, float expected)
        {
            Assert.Equal(expected, CombatPipeline.CombineReflectPct(passive, status), 3);
        }

        [Fact]
        public void DefensePipeline_DamageTakenPct_IsIndependentMultiplierAfterResist()
        {
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest { SourceKey = "form:truebody:dtaken", Stat = StatusStat.DamageTakenPct, Value = 30f, Duration = 25f }, 1f);
            ledger.Apply(new StatusRequest { SourceKey = "p:resall", Stat = StatusStat.ResAllPct, Value = 20f, Duration = 25f }, 1f);

            var packet = new IncomingDamagePacket { Fire = 100f };
            var res = CombatPipeline.ResolveIncomingPlayerHit(
                packet, ledger, new PlayerDefenseProfile(), isBlocking: false, now: 2f, out bool parried, out _);

            Assert.False(parried);
            // 全抗 20% -> 80；独立减伤 30% -> 80 * 0.7 = 56（与抗性相乘，不混算）
            Assert.Equal(56f, res.PostMitigationDamage, 3);
        }

        [Fact]
        public void DefensePipeline_DamageTakenPct_CapsAtFiftyMultiplier()
        {
            var ledger = new StatusLedger();
            // 120% 减伤（超 cap）应被钳到 50% -> 0.5x，而不是乘出负伤害
            ledger.Apply(new StatusRequest { SourceKey = "form:truebody:dtaken", Stat = StatusStat.DamageTakenPct, Value = 120f, Duration = 25f }, 1f);

            var packet = new IncomingDamagePacket { Slash = 100f };
            var res = CombatPipeline.ResolveIncomingPlayerHit(
                packet, ledger, new PlayerDefenseProfile(), isBlocking: false, now: 2f, out bool parried, out _);

            Assert.False(parried);
            Assert.Equal(50f, res.PostMitigationDamage, 3);
        }

        // ---------- m8-flatmitigation：固定减伤维（受击管道步骤 1）消费行为锁 ----------
        // 口径：先于任何抗性/护甲/格挡抵扣总伤，再以 scale = max(0, 总伤−N)/max(总伤, ε) 等比缩放**全部分量**。

        private static StatusLedger FlatLedger(float flat, float now = 1f)
        {
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest
            {
                SourceKey = ArchetypeRules.WeaponSourceDamageTakenFlat,   // m8-cleanup：字面源键改走 Core 常量单源
                DisplayName = "开武魂·固定减伤",
                Stat = StatusStat.DamageTakenFlat,
                Value = flat,
                Duration = float.PositiveInfinity
            }, now - 0.5f);
            return ledger;
        }

        [Theory]
        [InlineData(30f, 10f, 20f)]   // 简报原例：30 纯斩 −10 ⇒ 20 进抗性/护甲
        [InlineData(50f, 10f, 40f)]
        [InlineData(30f, 30f, 0f)]    // 总伤 = N
        [InlineData(30f, 40f, 0f)]    // 总伤 < N ⇒ 归零（不出负伤）
        public void FlatMitigation_SingleTypeIsReducedByExactlyN_KnownFromTheBrief(float total, float flat, float expected)
        {
            IncomingDamagePacket d = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                new IncomingDamagePacket { Slash = total }, FlatLedger(flat), new PlayerDefenseProfile(),
                isBlocking: false, now: 1f, out _, out _);

            Assert.Equal(expected, d.Slash, 4);
            Assert.Equal(expected, d.TotalDamage, 4);
        }

        [Theory]
        [InlineData(50f, 10f, 0.8f)]      // 50 伤扣 10 ⇒ 40/50
        [InlineData(10f, 10f, 0f)]       // 总伤 = N ⇒ 整份归零
        [InlineData(5f, 10f, 0f)]        // 总伤 < N ⇒ 整份归零（不是负伤）
        [InlineData(50f, 0f, 1f)]        // 无减伤 ⇒ 恒等（零影响）
        [InlineData(50f, -3f, 1f)]       // 负值（手改坏账本条目）⇒ 当无减伤，绝不反向增伤
        public void ComputeFlatMitigationScale_ReturnsTheProportionalFactor(float total, float flat, float expected)
        {
            Assert.Equal(expected, CombatPipeline.ComputeFlatMitigationScale(total, flat), 4);
        }

        [Fact]
        public void ComputeFlatMitigationScale_NonFiniteInputsAreIdentityNotPoison()
        {
            // 非有限值一律不结算（与 ComputeReflectDamage 同口径）：绝不把 Inf/NaN 乘进伤害分量
            Assert.Equal(1f, CombatPipeline.ComputeFlatMitigationScale(float.NaN, 10f), 4);
            Assert.Equal(1f, CombatPipeline.ComputeFlatMitigationScale(float.PositiveInfinity, 10f), 4);
            Assert.Equal(1f, CombatPipeline.ComputeFlatMitigationScale(50f, float.NaN), 4);
            Assert.Equal(1f, CombatPipeline.ComputeFlatMitigationScale(50f, float.PositiveInfinity), 4);
        }

        [Fact]
        public void FlatMitigation_RunsBeforeElementalResist_NotAfter()
        {
            // 30 斩 + 20 霜 = 50，N = 10，斩抗 50%、霜抗 0：
            //   固定减伤先：50 → (50−10)/50 = 0.8 ⇒ 24 斩 / 16 霜 ⇒ 斩抗后 12 + 16 = **28**
            //   若顺序反了（先抗性后减伤）：斩 30×0.5 = 15、霜 20（无霜抗） ⇒ 总 35 ⇒ scale = 25/35
            //   ⇒ 15×25/35 + 20×25/35 = 10.71 + 14.29 = **25.0**（本断言必红）
            var ledger = FlatLedger(10f);
            var profile = new PlayerDefenseProfile { ResSlashPct = 50f };
            var packet = new IncomingDamagePacket { Slash = 30f, Frost = 20f };

            IncomingDamagePacket d = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                packet, ledger, profile, isBlocking: false, now: 1f, out bool parried, out _);

            Assert.False(parried);
            Assert.Equal(12f, d.Slash, 3);
            Assert.Equal(16f, d.Frost, 3);
            Assert.Equal(28f, d.TotalDamage, 3);
        }

        [Fact]
        public void FlatMitigation_RunsBeforeBlockValueCut_NotAfter()
        {
            // 100 钝，N = 20，格挡值 1000（cut = 1000/2000 = 50%）：
            //   固定减伤先：100 → 80 ⇒ 格挡 50% ⇒ **40**
            //   若顺序反了（先格挡后减伤）：100 → 50 → (50−20)/50 ⇒ 30（本断言必红）
            var ledger = FlatLedger(20f);
            ledger.Apply(new StatusRequest { SourceKey = "skill:block", Stat = StatusStat.BlockValueFlat, Value = 1000f, Duration = 10f }, 0.5f);

            IncomingDamagePacket d = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                new IncomingDamagePacket { Blunt = 100f }, ledger, new PlayerDefenseProfile(), isBlocking: true, now: 1f, out _, out _);

            Assert.Equal(40f, d.TotalDamage, 3);
        }

        [Fact]
        public void FlatMitigation_ScalesEveryComponentByTheSameFactor_KeepingTheDistribution()
        {
            // 多类型 30 斩 + 20 霜，N = 10 ⇒ 每分量 ×0.8（24 / 16）。分布不变（3:2），
            // 若改成「按分量依次扣」（先扣物理）：斩 20 / 霜 20 ⇒ 本断言必红（偏袒物理的那种错口径）。
            var ledger = FlatLedger(10f);
            IncomingDamagePacket d = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                new IncomingDamagePacket { Slash = 30f, Frost = 20f }, ledger, new PlayerDefenseProfile(),
                isBlocking: false, now: 1f, out _, out _);

            Assert.Equal(24f, d.Slash, 3);
            Assert.Equal(16f, d.Frost, 3);
            Assert.Equal(0.6f, d.Slash / d.TotalDamage, 4);   // 份额仍 3:2（24/40；m8-cleanup：自公式断言改正字面真值）
        }

        [Fact]
        public void FlatMitigation_TotalNotAboveFlat_ZerosEveryComponent()
        {
            // 总伤 30 ≤ N 40 ⇒ 整份归零（含各分量），不得出现负伤或部分残留
            var ledger = FlatLedger(40f);
            IncomingDamagePacket d = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                new IncomingDamagePacket { Slash = 20f, Fire = 10f }, ledger, new PlayerDefenseProfile(),
                isBlocking: false, now: 1f, out _, out _);

            Assert.Equal(0f, d.Slash, 4);
            Assert.Equal(0f, d.Fire, 4);
            Assert.Equal(0f, d.TotalDamage, 4);
        }

        [Fact]
        public void FlatMitigation_AbsentOrZeroEntry_LeavesThePacketUntouched()
        {
            var packet = new IncomingDamagePacket { Slash = 30f, Frost = 20f };

            IncomingDamagePacket noLedger = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                packet, null, new PlayerDefenseProfile(), isBlocking: false, now: 1f, out _, out _);
            Assert.Equal(30f, noLedger.Slash, 4);
            Assert.Equal(20f, noLedger.Frost, 4);

            IncomingDamagePacket emptyLedger = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                packet, new StatusLedger(), new PlayerDefenseProfile(), isBlocking: false, now: 1f, out _, out _);
            Assert.Equal(50f, emptyLedger.TotalDamage, 4);

            IncomingDamagePacket zeroEntry = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                packet, FlatLedger(0f), new PlayerDefenseProfile(), isBlocking: false, now: 1f, out _, out _);
            Assert.Equal(50f, zeroEntry.TotalDamage, 4);
        }

        [Fact]
        public void FlatMitigation_ParryBranchStillZerosEverythingAndConsumesTheCharge()
        {
            // 弹反是全清分支（步骤 0）且先于固定减伤：带上减伤条目也不得把伤害“减一部分”，必须整份归零。
            var ledger = FlatLedger(10f);
            ledger.Apply(new StatusRequest { SourceKey = "skill:parry", Stat = StatusStat.Parry, Value = 1f, Duration = 5f, Charges = 1 }, 0.5f);

            IncomingDamagePacket d = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                new IncomingDamagePacket { Slash = 30f }, ledger, new PlayerDefenseProfile(),
                isBlocking: true, now: 1f, out bool parried, out _);

            Assert.True(parried);
            Assert.Equal(0f, d.TotalDamage, 4);
            // 充能已被核销（再挨一次就不再弹反）
            Assert.False(ledger.HasActiveCharge(StatusStat.Parry, 1f));
        }
    }
}
