using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// BA7 · 命中帧/多段/元素/多发/禁本体拳 的 Boss 复用核实＋Boss 案例锁（规格 v1.1 §2.1.4~§2.1.7／K6·K7·K8·K9；
    /// OB-14／OB-15）。**本单零新代码**：只做两件事——
    /// <list type="number">
    /// <item>把「Boss 走池后五个机制自动复用、不需要任何 Boss 特判」用**真实源码字面量**锁住（宿主门恒是
    ///   <c>MonsterAttackTemplateRules.AppliesTo</c>，无第二道 Boss 分支；三态门第二参恒 <c>false</c> ⇒ 门恒 Block）；</item>
    /// <item>把 N1／N2 第一手的 47 条 Boss 招事实做成**案例表**：多段 7 条（clip 内 5＋串联 2）、
    ///   元素 14 条、多发 4 条（＋Area bursts 惰性 3 条反例、S07 咆哮 2 条已剔、bursts=1 带间隔 2 条反例）、
    ///   非攻击 kind 3 条，并逐条喂 Core 唯一真源（ResolveStrikeDelaySeconds／AttackKindSettlesDamage／
    ///   TrueBodyDamageSplitRules.Resolve／MonsterAttackBurstRules.Resolve）验证结果＝第一手数值。</item>
    /// </list>
    /// <para>数据真源：<c>forensics-boss-anim-events.tsv</c>（N1，47 行）＋<c>forensics-boss-clean-audit.tsv</c>
    /// （N2，47 行）。**独立第一手复核**：本单用 UnityPy 直读原始 bundle（c4210710）重算 47 行的
    /// <c>Attack.m_attackType</c>／<c>ItemDrop.SharedData.m_damages</c>／<c>m_projectileBursts</c>／
    /// <c>m_burstInterval</c>／<c>m_projectiles</c> 与 47 条 clip 的 <c>m_Events</c>（Hit／OnAttackTrigger）
    /// 命中数与时刻，与两份 TSV **逐项 0 差异**（脚本 <c>E:/tools/dd-tmp/ba7-verify/</c>；详见 build-report-ba7.md）。</para>
    /// <para>离线锁不到（诚实，归端内 G-B07~G-B12）：运行时 clip.events 可读性、多段真掉 N 次血、远距离阴性对照、
    /// 元素 DoT 观感、25 连发 DPS 平衡、真身期按不出本体拳的实测。</para>
    /// </summary>
    public sealed class BossTrueBodyBa7Tests
    {
        private const float ChainMeasuredFirstLength = 3.6666667f; // N1：S08 两条串联招第一状态 clip 3.6667 / 倍率 1.0

        // ============================================================================================
        // Boss 47 条招第一手快照（N1 命中事件＋N2 伤害/发数；独立 UnityPy 直读复核 0 差异）
        //   HitTimes  —— N1 clip 内命中事件（Hit／OnAttackTrigger，升序；墙钟时刻 = 时刻 ÷ 状态倍率）
        //   Dmg       —— N2 dmg12 的 8 个战斗分量（钝/斩/刺/火/冰/雷/毒/灵；工具 chop/pickaxe 不入列）
        //   Bursts    —— N2 m_projectileBursts；BurstInterval ＝ m_burstInterval；PerBurst ＝ m_projectiles
        // ============================================================================================

        internal sealed class BossRow
        {
            public string Soul;
            public int Idx;
            public string Weapon;
            public int Kind;
            public float ClipLen;
            public float StateSpeed;
            public float[] HitTimes;
            public float[] Dmg;
            public int Bursts;
            public float BurstInterval;
            public int PerBurst;

            public BossRow(string soul, int idx, string weapon, int kind, float clipLen, float stateSpeed,
                float[] hitTimes, float[] dmg, int bursts, float burstInterval, int perBurst)
            {
                Soul = soul; Idx = idx; Weapon = weapon; Kind = kind; ClipLen = clipLen; StateSpeed = stateSpeed;
                HitTimes = hitTimes; Dmg = dmg; Bursts = bursts; BurstInterval = burstInterval; PerBurst = perBurst;
            }

            public string Key { get { return Soul + "#" + Idx + " " + Weapon; } }
            public bool HasElement { get { return Dmg[3] > 0f || Dmg[4] > 0f || Dmg[5] > 0f || Dmg[6] > 0f || Dmg[7] > 0f; } }
            public float CombatTotal { get { return Dmg[0] + Dmg[1] + Dmg[2] + Dmg[3] + Dmg[4] + Dmg[5] + Dmg[6] + Dmg[7]; } }
            public TrueBodyDamageVector Vector()
            {
                return new TrueBodyDamageVector(0f, Dmg[0], Dmg[1], Dmg[2], 0f, 0f, Dmg[3], Dmg[4], Dmg[5], Dmg[6], Dmg[7], 0f);
            }
        }

        private static readonly BossRow[] Rows =
        {
            new BossRow("S01", 0, "Eikthyr_antler", MonsterAttackKind.Horizontal, 1.4167f, 1.0000f, new float[] { 0.5988f }, new[] { 0.0f, 0.0f, 20.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S01", 1, "Eikthyr_charge", MonsterAttackKind.Horizontal, 2.2083f, 1.0000f, new float[] { 1.5643f }, new[] { 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 15.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S01", 2, "Eikthyr_stomp", MonsterAttackKind.Area, 3.7500f, 1.0000f, new float[] { 2.8894f }, new[] { 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 15.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S02", 0, "gd_king_rootspawn", MonsterAttackKind.Projectile, 2.3000f, 0.5000f, new float[] { 0.7307f }, new[] { 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S02", 1, "gd_king_scream", MonsterAttackKind.None, 3.2667f, 1.0000f, new float[] { 0.5906f }, new[] { 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S02", 2, "gd_king_shoot", MonsterAttackKind.Projectile, 2.0000f, 0.7000f, new float[] { 0.9089f }, new[] { 0.0f, 0.0f, 35.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 25, 0.1000f, 1),
            new BossRow("S02", 3, "gd_king_stomp", MonsterAttackKind.Area, 1.8000f, 1.0000f, new float[] { 0.6592f }, new[] { 60.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S03", 0, "bonemass_attack_aoe", MonsterAttackKind.Projectile, 5.8333f, 1.0000f, new float[] { 3.3002f }, new[] { 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 130.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S03", 1, "bonemass_attack_punch", MonsterAttackKind.Horizontal, 2.5000f, 1.0000f, new float[] { 1.1261f }, new[] { 80.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 50.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S03", 2, "bonemass_attack_throw", MonsterAttackKind.Projectile, 4.1667f, 1.0000f, new float[] { 3.1070f }, new[] { 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S04", 0, "dragon_taunt", MonsterAttackKind.None, 4.5833f, 1.0000f, new float[] { 1.9597f }, new[] { 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S04", 1, "dragon_bite", MonsterAttackKind.Horizontal, 1.2083f, 1.0000f, new float[] { 0.6022f }, new[] { 0.0f, 0.0f, 120.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S04", 2, "dragon_claw_left", MonsterAttackKind.Horizontal, 3.7500f, 1.2000f, new float[] { 2.0049f }, new[] { 0.0f, 110.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S04", 3, "dragon_claw_right", MonsterAttackKind.Horizontal, 3.7500f, 1.2000f, new float[] { 2.0173f }, new[] { 0.0f, 110.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S04", 4, "dragon_spit_shotgun", MonsterAttackKind.Projectile, 3.3333f, 1.0000f, new float[] { 0.8904f }, new[] { 0.0f, 0.0f, 30.0f, 0.0f, 200.0f, 0.0f, 0.0f, 0.0f }, 16, 0.0500f, 1),
            new BossRow("S04", 5, "dragon_coldbreath", MonsterAttackKind.Horizontal, 2.9167f, 1.5000f, new float[] { 1.8108f }, new[] { 0.0f, 0.0f, 0.0f, 0.0f, 200.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S05", 0, "GoblinKing_Beam", MonsterAttackKind.Projectile, 4.1667f, 1.0000f, new float[] { 2.0213f }, new[] { 0.0f, 0.0f, 0.0f, 40.0f, 0.0f, 20.0f, 0.0f, 0.0f }, 20, 0.1000f, 1),
            new BossRow("S05", 1, "GoblinKing_Meteors", MonsterAttackKind.Projectile, 5.8333f, 1.0000f, new float[] { 1.9094f }, new[] { 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S05", 2, "GoblinKing_Nova", MonsterAttackKind.Area, 5.0000f, 1.0000f, new float[] { 2.8107f }, new[] { 0.0f, 0.0f, 0.0f, 65.0f, 0.0f, 65.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S05", 3, "GoblinKing_Taunt", MonsterAttackKind.None, 5.4167f, 1.0000f, new float[] { 1.7293f }, new[] { 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S06", 0, "SeekerQueen_Teleport", MonsterAttackKind.Projectile, 4.3333f, 1.0000f, new float[] { 2.5346f }, new[] { 0.0f, 80.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S06", 1, "SeekerQueen_Rush", MonsterAttackKind.Horizontal, 2.6667f, 1.0000f, new float[] { 1.4433f }, new[] { 0.0f, 100.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S06", 2, "SeekerQueen_Bite", MonsterAttackKind.Horizontal, 3.1000f, 1.0000f, new float[] { 1.8193f }, new[] { 0.0f, 0.0f, 140.0f, 0.0f, 0.0f, 0.0f, 100.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S06", 3, "SeekerQueen_Call", MonsterAttackKind.Projectile, 3.8333f, 1.0000f, new float[] { 2.9176f }, new[] { 0.0f, 80.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S06", 4, "SeekerQueen_Spit", MonsterAttackKind.Projectile, 3.6667f, 1.0000f, new float[] { 1.4790f }, new[] { 40.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 40.0f, 0.0f }, 20, 0.0500f, 1),
            new BossRow("S06", 5, "SeekerQueen_Slap", MonsterAttackKind.Horizontal, 2.3333f, 1.0000f, new float[] { 1.0630f }, new[] { 0.0f, 130.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S06", 6, "SeekerQueen_PierceAOE", MonsterAttackKind.Area, 2.6667f, 1.0000f, new float[] { 0.8574f, 0.9602f }, new[] { 0.0f, 0.0f, 150.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S07", 0, "Fader_Fissure", MonsterAttackKind.Projectile, 4.2333f, 1.0000f, new float[] { 2.8788f }, new[] { 0.0f, 0.0f, 120.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 3.0000f, 1),
            new BossRow("S07", 1, "Fader_Bite", MonsterAttackKind.Horizontal, 3.3333f, 1.0000f, new float[] { 1.2698f }, new[] { 0.0f, 0.0f, 210.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S07", 2, "Fader_Claw_Left", MonsterAttackKind.Horizontal, 4.6667f, 1.0000f, new float[] { 1.2357f }, new[] { 0.0f, 0.0f, 200.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S07", 3, "Fader_Claw_Right", MonsterAttackKind.Horizontal, 4.6667f, 1.0000f, new float[] { 1.2357f }, new[] { 0.0f, 0.0f, 200.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S07", 4, "Fader_Spin", MonsterAttackKind.Area, 4.3333f, 1.0000f, new float[] { 1.3000f }, new[] { 0.0f, 0.0f, 140.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 4, 0.6500f, 1),
            new BossRow("S07", 5, "Fader_Flamebreath", MonsterAttackKind.Projectile, 4.6667f, 1.0000f, new float[] { 2.3410f }, new[] { 0.0f, 0.0f, 0.0f, 60.0f, 0.0f, 0.0f, 0.0f, 60.0f }, 1, 0.0000f, 1),
            new BossRow("S07", 6, "Fader_Meteors", MonsterAttackKind.Projectile, 6.6667f, 1.0000f, new float[] { 1.1654f }, new[] { 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S07", 7, "Fader_Roar", MonsterAttackKind.Projectile, 5.0000f, 1.0000f, new float[] { 1.5276f }, new[] { 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 4, 0.5000f, 2),
            new BossRow("S07", 8, "Fader_WallOfFire", MonsterAttackKind.Projectile, 3.1667f, 1.0000f, new float[] { 1.4250f }, new[] { 0.0f, 0.0f, 120.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S07", 9, "Fader_Meteors_Intense", MonsterAttackKind.Projectile, 6.6667f, 1.0000f, new float[] { 1.1654f }, new[] { 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S07", 10, "Fader_Fissure_Intense", MonsterAttackKind.Projectile, 4.2333f, 1.0000f, new float[] { 2.8788f }, new[] { 0.0f, 0.0f, 120.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 3.0000f, 1),
            new BossRow("S07", 11, "Fader_Roar_Intense", MonsterAttackKind.Projectile, 5.0000f, 1.0000f, new float[] { 1.5276f }, new[] { 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 4, 0.5000f, 2),
            new BossRow("S08", 0, "FrozenKing_P3_ChainSlam_L_double", MonsterAttackKind.Vertical, 3.6667f, 1.0000f, new float[] { 1.4286f }, new[] { 120.0f, 0.0f, 0.0f, 50.0f, 50.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S08", 1, "FrozenKing_P3_ChainSlam_R_double", MonsterAttackKind.Vertical, 3.6667f, 1.0000f, new float[] { 1.4286f }, new[] { 120.0f, 0.0f, 0.0f, 50.0f, 50.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S08", 2, "FrozenKing_Punch_AOE", MonsterAttackKind.Area, 4.6667f, 1.0000f, new float[] { 1.2394f, 2.1446f, 3.0798f }, new[] { 150.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 4, 0.6500f, 1),
            new BossRow("S08", 3, "FrozenKing_ChainFlurry", MonsterAttackKind.Horizontal, 4.1667f, 1.0000f, new float[] { 2.4572f, 2.5505f, 2.6373f, 2.7306f }, new[] { 250.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S08", 4, "FrozenKing_DoubleSweep", MonsterAttackKind.Horizontal, 3.3333f, 1.0000f, new float[] { 0.8867f, 2.0326f }, new[] { 150.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S08", 5, "FrozenKing_SpikeRain", MonsterAttackKind.Projectile, 5.0000f, 1.0000f, new float[] { 3.3487f }, new[] { 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S08", 6, "FrozenKing_tendrilspawn", MonsterAttackKind.Projectile, 3.2667f, 1.0000f, new float[] { 1.0137f }, new[] { 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }, 1, 0.0000f, 1),
            new BossRow("S08", 7, "FrozenKing_P3_ChainWhirl", MonsterAttackKind.Area, 5.0000f, 1.0000f, new float[] { 1.2262f, 2.4491f }, new[] { 120.0f, 0.0f, 0.0f, 50.0f, 50.0f, 0.0f, 0.0f, 0.0f }, 4, 0.6500f, 1),
        };

        private static BossRow Row(string key)
        {
            return Rows.Single(r => r.Key == key);
        }

        // ============================================================================================
        // ① 快照卫生（47 行、逐只条数、kind 分布、47/47 有命中事件）
        // ============================================================================================

        [Fact]
        public void OB14_BossSnapshot_Is47Rows_AllHaveHitEvents_CountsMatchN1()
        {
            Assert.Equal(47, Rows.Length);
            Assert.Equal(47, Rows.Select(r => r.Key).Distinct().Count());

            // N1 §结论 1：逐只条数 3/4/3/6/4/7/12/8
            var perSoul = Rows.GroupBy(r => r.Soul).OrderBy(g => g.Key).Select(g => g.Key + ":" + g.Count()).ToArray();
            Assert.Equal(new[] { "S01:3", "S02:4", "S03:3", "S04:6", "S05:4", "S06:7", "S07:12", "S08:8" }, perSoul);

            // N2 attack_type 分布：Horizontal 15／Vertical 2／Projectile 20／Area 7／None 3
            Assert.Equal(15, Rows.Count(r => r.Kind == MonsterAttackKind.Horizontal));
            Assert.Equal(2, Rows.Count(r => r.Kind == MonsterAttackKind.Vertical));
            Assert.Equal(20, Rows.Count(r => r.Kind == MonsterAttackKind.Projectile));
            Assert.Equal(7, Rows.Count(r => r.Kind == MonsterAttackKind.Area));
            Assert.Equal(3, Rows.Count(r => r.Kind == MonsterAttackKind.None));

            // N1 §结论 2：47/47 全部有命中事件（Hit 或 OnAttackTrigger）⇒ K8 零回落口径成立
            Assert.All(Rows, r => Assert.True(r.HitTimes.Length >= 1, r.Key + " 无命中事件（K8 零回落前提被破坏）"));
            Assert.Equal(55, Rows.Sum(r => r.HitTimes.Length)); // 42×1 + 3×2 + 1×3 + 1×4 = 55

            // 8 只 Boss 全在池门内（BA5 放开 AppliesTo ⇒ 复用链的入口门含 Boss）
            foreach (string soul in new[] { "S01", "S02", "S03", "S04", "S05", "S06", "S07", "S08" })
                Assert.True(MonsterAttackTemplateRules.AppliesTo(soul), soul + " 不在 AppliesTo 池门内");
        }

        // ============================================================================================
        // ② K8 命中帧：45 条（47 − 串联 2 条另测）逐条投 Core（比例 → 每段延迟），延迟＝N1 命中事件墙钟时刻
        // ============================================================================================

        [Fact]
        public void OB14_HitFrame_AllBossClipRows_DelayEqualsHitEventTime_NoFallback()
        {
            int checkedRows = 0;
            foreach (var r in Rows)
            {
                // 串联 2 条（S08#0/#1）走 BA6 烘焙表另测（它们的「实测长度」是整链锁窗、命中比例是两段时刻）
                if (r.Key == "S08#0 FrozenKing_P3_ChainSlam_L_double"
                    || r.Key == "S08#1 FrozenKing_P3_ChainSlam_R_double") continue;
                checkedRows++;

                var names = Enumerable.Repeat(MonsterAttackTimingRules.HitEventFunctionHit, r.HitTimes.Length).ToArray();
                float[] ratios = MonsterAttackTimingRules.ResolveHitEventRatios(r.HitTimes, names, r.ClipLen);
                Assert.Equal(r.HitTimes.Length, ratios.Length);

                // 宿主实测长度 = AnimatorStateInfo.length = clip 长度 ÷ 状态倍率（非 1 倍率的 5 条也在内）
                float measured = r.ClipLen / r.StateSpeed;
                float[] delays = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(measured, 1.0f, ratios);

                // 段数＝命中事件数（不许回落成单段：写死 1 段 ⇒ 多段 5 条立刻红）
                Assert.Equal(r.HitTimes.Length, delays.Length);
                for (int i = 0; i < delays.Length; i++)
                    Assert.Equal(r.HitTimes[i] / r.StateSpeed, delays[i], 3);
            }
            Assert.Equal(45, checkedRows); // 47 − 串联 2 条
        }

        // ============================================================================================
        // ③ K6 多段：clip 内恰 5 条（＋串联 2 条＝7），段数与时刻逐条对 N1
        // ============================================================================================

        [Fact]
        public void OB14_MultiHit_ClipInternalAreExactlyFive_PlusTwoChained_EqualsSeven()
        {
            var multi = Rows.Where(r => r.HitTimes.Length >= 2).ToArray();
            Assert.Equal(5, multi.Length);
            Assert.Equal(new[]
            {
                "S06#6 SeekerQueen_PierceAOE",       // 2 段（0.8574 / 0.9602）
                "S08#2 FrozenKing_Punch_AOE",        // 3 段（1.2394 / 2.1446 / 3.0798）
                "S08#3 FrozenKing_ChainFlurry",      // 4 段（2.4572 / 2.5505 / 2.6373 / 2.7306）——Boss 段数最多
                "S08#4 FrozenKing_DoubleSweep",      // 2 段（0.8867 / 2.0326）
                "S08#7 FrozenKing_P3_ChainWhirl",    // 2 段（1.2262 / 2.4491）
            }.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            multi.Select(r => r.Key).OrderBy(x => x, StringComparer.Ordinal).ToArray());

            // 段数逐条（规格 §2.1.4）
            Assert.Equal(2, Row("S06#6 SeekerQueen_PierceAOE").HitTimes.Length);
            Assert.Equal(3, Row("S08#2 FrozenKing_Punch_AOE").HitTimes.Length);
            Assert.Equal(4, Row("S08#3 FrozenKing_ChainFlurry").HitTimes.Length);
            Assert.Equal(2, Row("S08#4 FrozenKing_DoubleSweep").HitTimes.Length);
            Assert.Equal(2, Row("S08#7 FrozenKing_P3_ChainWhirl").HitTimes.Length);

            // 串联 2 条由 BA6 烘焙表驱动（S08#0/#1）⇒ 多段总数 = 5 + 2 = 7（K6 对 Boss 的完整工作量）
            Assert.Equal(2, MonsterAttackChainRules.Count);
            Assert.Equal(7, multi.Length + MonsterAttackChainRules.Count);
            foreach (string k in new[] { "S08#0 FrozenKing_P3_ChainSlam_L_double", "S08#1 FrozenKing_P3_ChainSlam_R_double" })
                Assert.Single(Rows, r => r.Key == k);
        }

        [Fact]
        public void OB14_MultiHit_Delays_EqualN1HitTimes_PerSegmentSettles()
        {
            foreach (var r in Rows.Where(r => r.HitTimes.Length >= 2))
            {
                var names = Enumerable.Repeat(MonsterAttackTimingRules.HitEventFunctionHit, r.HitTimes.Length).ToArray();
                float[] ratios = MonsterAttackTimingRules.ResolveHitEventRatios(r.HitTimes, names, r.ClipLen);
                float[] delays = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(r.ClipLen / r.StateSpeed, 1.0f, ratios);

                Assert.Equal(r.HitTimes.Length, delays.Length);
                for (int i = 0; i < delays.Length; i++)
                    Assert.Equal(r.HitTimes[i] / r.StateSpeed, delays[i], 3);
                for (int i = 1; i < delays.Length; i++) Assert.True(delays[i] >= delays[i - 1]); // 升序（逐段按时刻结算前提）
            }

            // 排程容量够用：MaxPendingAttacks=8 ≥ Boss 最多 4 段；HardDrop 10.5 > 最长段时刻 3.0798
            Assert.Equal(8, MonsterAttackTimingRules.MaxPendingAttacks);
            Assert.True(MonsterAttackTimingRules.MaxPendingAttacks >= 4);
            Assert.True(MonsterAttackTimingRules.HardDropSeconds > 10f);
            Assert.True(MonsterAttackTimingRules.HardDropSeconds > 3.0798f);
        }

        [Fact]
        public void OB14_ChainTwoCases_FeedBa6Table_ProduceTwoSegmentsAtN1Times()
        {
            Assert.Equal(2, MonsterAttackChainRules.Count);
            foreach (var d in MonsterAttackChainRules.Descriptors)
            {
                Assert.Equal("S08", d.SoulId);
                var res = MonsterAttackChainRules.ResolveChainedLockAndSegments(d.FirstStateHash, ChainMeasuredFirstLength);
                Assert.True(res.Chained);

                // N1：整招 2 段命中（≈1.429s、≈2.763s）、整链墙钟 ≈4.628s
                Assert.Equal(4.6281f, res.LockSeconds, 3);
                Assert.Equal(2, res.SegmentSeconds.Length);
                Assert.Equal(1.429f, res.SegmentSeconds[0], 2);
                Assert.Equal(2.763f, res.SegmentSeconds[1], 2);

                // 命中比例（BA6 回传）→ Core 延迟重载：仍精确回到两段 N1 时刻（下游零改口径）
                float[] delays = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(res.LockSeconds, 1.0f, res.SegmentHitRatios);
                Assert.Equal(2, delays.Length);
                Assert.Equal(1.429f, delays[0], 2);
                Assert.Equal(2.763f, delays[1], 2);

                // chain 锁窗过坏值门（< MaxLockSeconds 10.0），段 2 不被 HardDrop 丢
                Assert.True(res.LockSeconds < TrueFormCastAnimRules.MaxLockSeconds);
                Assert.True(res.SegmentSeconds[1] < MonsterAttackTimingRules.HardDropSeconds);
            }
        }

        // ============================================================================================
        // ④ 非攻击 kind：3 条 None 有命中事件但不结算（S02#1／S04#0／S05#3）
        // ============================================================================================

        [Fact]
        public void OB14_NonAttackKind_ExactlyThreeBossRows_DoNotSettle_EvenWithHitEvents()
        {
            var none = Rows.Where(r => r.Kind == MonsterAttackKind.None).ToArray();
            Assert.Equal(3, none.Length);
            Assert.Equal(new[]
            {
                "S02#1 gd_king_scream",
                "S04#0 dragon_taunt",
                "S05#3 GoblinKing_Taunt",
            }.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            none.Select(r => r.Key).OrderBy(x => x, StringComparer.Ordinal).ToArray());

            foreach (var r in none)
            {
                // 事实：None 招的 clip 也带命中事件（所以必须「先判 kind，不是见 Hit 就结算」）
                Assert.True(r.HitTimes.Length >= 1);
                // 判据：非攻击 kind 不结算（原版 DoNonAttack 无伤）
                Assert.False(MonsterAttackTimingRules.AttackKindSettlesDamage(r.Kind), r.Key + " 非攻击 kind 竟被判结算");
            }

            // 其余 44 条（含 Area 7 条）照常结算：判据不是「一律 false」
            var settle = Rows.Where(r => r.Kind != MonsterAttackKind.None).ToArray();
            Assert.Equal(44, settle.Length);
            Assert.All(settle, r => Assert.True(MonsterAttackTimingRules.AttackKindSettlesDamage(r.Kind), r.Key));
        }

        // ============================================================================================
        // ⑤ K7 元素多分量：14 条含元素分量（fire/frost/lightning/poison/spirit 任一 > 0）
        // ============================================================================================

        [Fact]
        public void OB15_ElementCases_AreExactlyFourteen()
        {
            var el = Rows.Where(r => r.HasElement).ToArray();
            Assert.Equal(14, el.Length);
            Assert.Equal(new[]
            {
                "S01#1 Eikthyr_charge",                   // lightning=15
                "S01#2 Eikthyr_stomp",                    // lightning=15
                "S03#0 bonemass_attack_aoe",              // poison=130
                "S03#1 bonemass_attack_punch",            // blunt=80,poison=50
                "S04#4 dragon_spit_shotgun",              // pierce=30,frost=200（⑥豁免保留在池内）
                "S04#5 dragon_coldbreath",                // frost=200
                "S05#0 GoblinKing_Beam",                  // fire=40,lightning=20
                "S05#2 GoblinKing_Nova",                  // fire=65,lightning=65
                "S06#2 SeekerQueen_Bite",                 // pierce=140,poison=100
                "S06#4 SeekerQueen_Spit",                 // blunt=40,poison=40（K-B10 剥离后入轮播）
                "S07#5 Fader_Flamebreath",                // fire=60,spirit=60（⑦接管）
                "S08#0 FrozenKing_P3_ChainSlam_L_double", // blunt=120,fire=50,frost=50
                "S08#1 FrozenKing_P3_ChainSlam_R_double", // blunt=120,fire=50,frost=50
                "S08#7 FrozenKing_P3_ChainWhirl",         // blunt=120,fire=50,frost=50
            }.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            el.Select(r => r.Key).OrderBy(x => x, StringComparer.Ordinal).ToArray());
        }

        [Fact]
        public void OB15_ElementSplit_KeepsEveryComponent_ProportionalToAsset_SumEqualsTotal()
        {
            const float total = 1000f;
            foreach (var r in Rows.Where(r => r.HasElement))
            {
                var asset = r.Vector();
                TrueBodyDamageSplit split = TrueBodyDamageSplitRules.Resolve(asset, total, "blunt");

                // 资产有 >0 战斗分量 ⇒ 必走「按比例分配」，绝不是只取最大分量一种
                Assert.Equal(TrueBodyDamageSplitKind.Proportional, split.Kind);
                Assert.True(split.Damage.CombatTotal > 0f, r.Key);

                // 逐分量：份额 = 总量 × 资产分量 / 战斗分量之和（误差容限 0.05）
                float sum = r.CombatTotal;
                float[] allocated = { split.Damage.Blunt, split.Damage.Slash, split.Damage.Pierce, split.Damage.Fire,
                    split.Damage.Frost, split.Damage.Lightning, split.Damage.Poison, split.Damage.Spirit };
                for (int i = 0; i < 8; i++)
                {
                    float expected = total * (r.Dmg[i] / sum);
                    Assert.True(Math.Abs(expected - allocated[i]) < 0.05f,
                        r.Key + " 分量 " + i + " 份额不符：期望 " + expected + " 实得 " + allocated[i]);
                    if (r.Dmg[i] <= 0f) Assert.Equal(0f, allocated[i]); // 资产 0 分量不得凭空长出
                    else Assert.True(allocated[i] > 0f);
                }
                // 份额之和恰等于总量（浮点余数归最大分量 ⇒ 一进一出守恒）
                Assert.True(Math.Abs((double)total - split.Damage.SumAll()) < 0.05d, r.Key + " 份额和不等于总量");
                // 工具/通用分量输出恒 0（B6 口径 includeToolComponents=false）
                Assert.Equal(0f, split.Damage.Chop);
                Assert.Equal(0f, split.Damage.Pickaxe);
                Assert.Equal(0f, split.Damage.Damage);

                // 主伤类型 = 资产最大战斗分量（8 口径单源）
                Assert.Equal(TrueBodyDamageSplitRules.MainDamageType(asset), split.MainType);
            }

            // 点名案例（规格 §2.1.5 列出的五组）：主类型与多分量份额都对
            var s08 = TrueBodyDamageSplitRules.Resolve(Row("S08#0 FrozenKing_P3_ChainSlam_L_double").Vector(), total, "blunt");
            Assert.Equal("blunt", s08.MainType);
            Assert.Equal(total * 50f / 220f, s08.Damage.Fire, 2);
            Assert.Equal(total * 50f / 220f, s08.Damage.Frost, 2);
            Assert.Equal(total * 120f / 220f, s08.Damage.Blunt, 2);
            Assert.Equal("fire", TrueBodyDamageSplitRules.Resolve(Row("S07#5 Fader_Flamebreath").Vector(), 500f, "fire").MainType);
            Assert.Equal("pierce", TrueBodyDamageSplitRules.Resolve(Row("S06#2 SeekerQueen_Bite").Vector(), 500f, "pierce").MainType);
            Assert.Equal("lightning", TrueBodyDamageSplitRules.Resolve(Row("S01#1 Eikthyr_charge").Vector(), 500f, "pierce").MainType);
            // Q25（元素优先于物理）：S06#4 blunt=40 == poison=40 平手 ⇒ 主伤标签 poison（份额仍 20/20）
            var spit = TrueBodyDamageSplitRules.Resolve(Row("S06#4 SeekerQueen_Spit").Vector(), 500f, "blunt");
            Assert.Equal("poison", spit.MainType);
            Assert.Equal(250f, spit.Damage.Blunt, 2);
            Assert.Equal(250f, spit.Damage.Poison, 2);
            var beam = TrueBodyDamageSplitRules.Resolve(Row("S05#0 GoblinKing_Beam").Vector(), 600f, "fire");
            Assert.Equal("fire", beam.MainType);
            Assert.Equal(600f * 20f / 60f, beam.Damage.Lightning, 2);
        }

        // ============================================================================================
        // ⑥ K5 多发：投射物且 bursts≥2 恰 6 条＝在轮播 4 条（25/16/20/20）＋S07 咆哮 2 条（K-B12 已剔）
        // ============================================================================================

        [Fact]
        public void OB15_MultiBurst_ProjectileCases_AreExactlySix_FourRotated_TwoRoarExcluded()
        {
            var pm = Rows.Where(r => r.Kind == MonsterAttackKind.Projectile && r.Bursts >= 2).ToArray();
            Assert.Equal(6, pm.Length);

            var rotated = pm.Where(r => r.Soul != "S07").ToArray();
            Assert.Equal(new[]
            {
                "S02#2 gd_king_shoot",            // 25 × 0.10s（窗 2.40s）根刺
                "S04#4 dragon_spit_shotgun",      // 16 × 0.05s（窗 0.75s）冰球（K-B5 保留）
                "S05#0 GoblinKing_Beam",          // 20 × 0.10s（窗 1.90s）光束
                "S06#4 SeekerQueen_Spit",         // 20 × 0.05s（窗 0.95s）酸液（K-B10 剥离后入轮播）
            }.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            rotated.Select(r => r.Key).OrderBy(x => x, StringComparer.Ordinal).ToArray());

            // S07 咆哮 2 条（4 发 × 2 颗/发＝8 颗）——K-B12 已剔出池，不属多发表（记录但不排）
            var roar = pm.Where(r => r.Soul == "S07").ToArray();
            Assert.Equal(2, roar.Length);
            Assert.Equal(new[] { "S07#11 Fader_Roar_Intense", "S07#7 Fader_Roar" }
                .OrderBy(x => x, StringComparer.Ordinal).ToArray(),
                roar.Select(r => r.Key).OrderBy(x => x, StringComparer.Ordinal).ToArray());
        }

        [Fact]
        public void OB15_MultiBurst_Resolve_GivesN2ShotCountsIntervalsAndWindow()
        {
            var expected = new Dictionary<string, float>
            {
                { "S02#2 gd_king_shoot", 2.40f },
                { "S04#4 dragon_spit_shotgun", 0.75f },
                { "S05#0 GoblinKing_Beam", 1.90f },
                { "S06#4 SeekerQueen_Spit", 0.95f },
            };
            foreach (var kv in expected)
            {
                var r = Row(kv.Key);
                Assert.Equal(1, r.PerBurst); // N2：四条的 m_projectiles 都是 1
                var spec = new MonsterAttackBurstSpec(r.Kind, r.Bursts, r.BurstInterval, r.PerBurst, 0f);
                MonsterAttackBurstPlan plan = MonsterAttackBurstRules.Resolve(spec);

                Assert.Equal(MonsterAttackBurstKind.MultiBurst, plan.Kind);
                Assert.True(plan.SchedulesExtra, kv.Key);
                Assert.Equal(r.Bursts, plan.TotalBursts);       // 25 / 16 / 20 / 20
                Assert.Equal(r.Bursts - 1, plan.ExtraBursts);
                Assert.Equal(r.BurstInterval, plan.IntervalSeconds, 4);
                Assert.Equal(r.PerBurst, plan.ProjectilesPerBurst);

                // 发射窗 = (总发数 − 1) × 间隔 = N2 burst_wall_clock_s；都必须短于演出锁上限与最长 Boss 墙钟
                float window = plan.OffsetSeconds(plan.TotalBursts - 1);
                Assert.Equal(kv.Value, window, 2);
                Assert.True(window < TrueFormCastAnimRules.MaxLockSeconds);
                Assert.True(window < 6.667f); // N1 最长 Boss 墙钟（S07 Taunt）
            }
            Assert.Equal(25, Row("S02#2 gd_king_shoot").Bursts);
            Assert.Equal(16, Row("S04#4 dragon_spit_shotgun").Bursts);
            Assert.Equal(20, Row("S05#0 GoblinKing_Beam").Bursts);
            Assert.Equal(20, Row("S06#4 SeekerQueen_Spit").Bursts);
        }

        // ============================================================================================
        // ⑦ 反例：Area 分支不读 m_projectileBursts（S07#4／S08#2／S08#7 的 bursts=4 不是 4 发）
        // ============================================================================================

        [Fact]
        public void OB15_AreaBursts_Four_AreNeverScheduledAsMultiBurst()
        {
            var areaBursts = Rows.Where(r => r.Kind == MonsterAttackKind.Area && r.Bursts != 1).ToArray();
            Assert.Equal(3, areaBursts.Length);
            Assert.Equal(new[]
            {
                "S07#4 Fader_Spin",
                "S08#2 FrozenKing_Punch_AOE",       // 与多段 3 段同一招：靠动画命中事件，不靠 bursts
                "S08#7 FrozenKing_P3_ChainWhirl",   // 与多段 2 段同一招
            }.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            areaBursts.Select(r => r.Key).OrderBy(x => x, StringComparer.Ordinal).ToArray());

            foreach (var r in areaBursts)
            {
                Assert.Equal(4, r.Bursts); // N2 原始值确实是 4
                var spec = new MonsterAttackBurstSpec(r.Kind, r.Bursts, r.BurstInterval, r.PerBurst, 0f);
                MonsterAttackBurstPlan plan = MonsterAttackBurstRules.Resolve(spec);

                // Area 分支不消费 m_projectileBursts：不排多发、总发数恒 1、补发 0
                Assert.Equal(MonsterAttackBurstKind.NotScheduled, plan.Kind);
                Assert.False(plan.SchedulesExtra, r.Key + " Area bursts 竟被排成多发（Area 惰性口径被破坏）");
                Assert.Equal(1, plan.TotalBursts);
                Assert.Equal(0, plan.ExtraBursts);
                Assert.Equal(1, MonsterAttackBurstRules.ResolveTotalBursts(r.Kind, r.Bursts));
            }

            // 正对照：同样的 bursts=4/0.65 换成 Projectile 才会被排成 4 发（证判据真在按 kind 分流，不是恒不排）
            var ctrl = new MonsterAttackBurstSpec(MonsterAttackKind.Projectile, 4, 0.65f, 1, 0f);
            MonsterAttackBurstPlan ctrlPlan = MonsterAttackBurstRules.Resolve(ctrl);
            Assert.Equal(MonsterAttackBurstKind.MultiBurst, ctrlPlan.Kind);
            Assert.Equal(4, ctrlPlan.TotalBursts);
            Assert.True(ctrlPlan.SchedulesExtra);
            Assert.Equal(4, MonsterAttackBurstRules.ResolveTotalBursts(MonsterAttackKind.Projectile, 4));
        }

        [Fact]
        public void OB15_SingleBurstWithInterval_BossFissure_IsNotScheduled()
        {
            // N2：S07#0/#10 裂隙 bursts=1 但 burstInterval=3.0 ⇒ 间隔字段不消费（不是多发）
            var rows = Rows.Where(r => r.Bursts == 1 && r.BurstInterval > 0f).ToArray();
            Assert.Equal(2, rows.Length);
            Assert.Equal(new[] { "S07#0 Fader_Fissure", "S07#10 Fader_Fissure_Intense" },
                rows.Select(r => r.Key).ToArray());
            foreach (var r in rows)
            {
                Assert.Equal(3f, r.BurstInterval, 2);
                var spec = new MonsterAttackBurstSpec(r.Kind, r.Bursts, r.BurstInterval, r.PerBurst, 0f);
                MonsterAttackBurstPlan plan = MonsterAttackBurstRules.Resolve(spec);
                Assert.Equal(MonsterAttackBurstKind.NotScheduled, plan.Kind);
                Assert.False(plan.SchedulesExtra);
                Assert.Equal(1, plan.TotalBursts);
                Assert.Equal(0, plan.ExtraBursts);
            }
        }

        // ============================================================================================
        // ⑧ 复用核实（零新代码）：宿主链路里没有 Boss 特判——入口门恒为 AppliesTo
        // ============================================================================================

        [Fact]
        public void BA7_Reuse_BeastAttackRuntime_HasNoBossExclusion_AndWiresAllFourMechanisms()
        {
            string runtime = ReadCode("src/BeastAttackRuntime.cs");

            // 无任何 Boss（S0x）/兽（B0x）字面量特判：Boss 走的是与兽完全同一条链路
            Assert.DoesNotContain("\"S0", runtime);
            Assert.DoesNotContain("\"B0", runtime);

            // 入口门：CanExecute / TryExecute 只以 AppliesTo 为门（BA5 已放开 Boss）
            Assert.Contains("if (!MonsterAttackTemplateRules.AppliesTo(soulId)) return false;", runtime);

            // K8+K6：测量回传 → Core 命中帧/多段延迟 → 逐段结算（段数＝delay 数组长度，非写死 1）
            Assert.Contains("MonsterAttackTimingRules.ResolveStrikeDelaySeconds(measured, animatorSpeed, hitRatios)", runtime);
            Assert.Contains("s_pending[i].SegmentCount = deliverAt.Length;", runtime);
            Assert.Contains("while (s_pending[i].NextSegment < s_pending[i].SegmentCount", runtime);
            Assert.Contains("s_pending[slot].SegmentCount = 1;", runtime); // 未测到前的单段初值（随后必被 deliverAt.Length 覆盖）

            // K7：ApplyOurDamage → TrueBodyDamageSplitRules.Resolve（工具分量参走缺省＝false，不参与比例）
            Assert.Contains("TrueBodyDamageSplitRules.Resolve(in asset, dmg, fallbackType)", runtime);
            Assert.DoesNotContain("TrueBodyDamageSplitRules.Resolve(in asset, dmg, fallbackType, true)", runtime);

            // K5：Fire → MonsterAttackBurstRules.Resolve → SchedulesExtra ⇒ 当场发第 0 发＋补发队列
            Assert.Contains("MonsterAttackBurstRules.Resolve(in burstSpec)", runtime);
            Assert.Contains("if (burstPlan.SchedulesExtra)", runtime);
            Assert.Contains("ScheduleExtraBursts(soulId, trigger, payload, burstPlan, Time.time)", runtime);

            // 宿主不另写第二份「几发/间隔」判据
            Assert.DoesNotContain("m_projectileBursts ==", runtime);
        }

        [Fact]
        public void BA7_Reuse_MeasureChannel_CoversBoss_AndPublishesHitRatios()
        {
            string anim = ReadCode("src/BeastTrueFormAnim.cs");

            // 测量通道的唯一门也是 AppliesTo（BA5/BA6 复用，无 Boss 新门）：模板魂停用上升沿轮播的字面量保留
            Assert.Contains("&& !MonsterAttackTemplateRules.AppliesTo(SoulId))", anim);
            // 同一测量帧发布长度＋速度＋命中比例（K8 数据源）
            Assert.Contains("PublishMeasuredAttackLength(length);", anim);
            Assert.Contains("_castMeasureHitRatios = settle == TrueFormCastMeasureRules.MeasureSettleFallback", anim);
            Assert.Contains("ReadCurrentClipHitRatios(settle == TrueFormCastMeasureRules.MeasureSettleReadNext)", anim);
            Assert.Contains("s_measureHitRatios = _castMeasureHitRatios ?? Array.Empty<float>();", anim);
        }

        // ============================================================================================
        // ⑨ K9 禁本体徒手拳：三态门第二参恒 false ⇒ 真身期（含 Boss）恒 Block
        // ============================================================================================

        [Fact]
        public void BA7_Gate_AlwaysBlock_ForBoss_TruthTable()
        {
            // 真身接管期 ∧ 第二参恒 false ⇒ 无论手持徒手件与否都是 Block（AllowUnarmedHit 永远到不了）
            Assert.Equal(TrueBodyAttackGate.Block, TrueBodyAttackGateRules.Decide(true, false, true));
            Assert.Equal(TrueBodyAttackGate.Block, TrueBodyAttackGateRules.Decide(true, false, false));
            // 非真身期仍 PassThrough（旧武魂门逐字保留）
            Assert.Equal(TrueBodyAttackGate.PassThrough, TrueBodyAttackGateRules.Decide(false, false, true));
            Assert.Equal(TrueBodyAttackGate.PassThrough, TrueBodyAttackGateRules.Decide(false, false, false));
            // 对照：若第二参真为 true，徒手才放行（证恒 Block 是因为传了 false，不是判据本身失灵）
            Assert.Equal(TrueBodyAttackGate.AllowUnarmedHit, TrueBodyAttackGateRules.Decide(true, true, true));
            Assert.Equal(TrueBodyAttackGate.Block, TrueBodyAttackGateRules.Decide(true, true, false));
        }

        [Fact]
        public void BA7_Gate_HostPassesLiteralFalse_ForBossAndBeast_Source()
        {
            string skill = ReadCode("src/SkillSystem.cs");
            string flat = Collapse(skill);

            // 唯一消费点传死 false（K9）：SoulNeedsRealHit 方法体保留但 Prefix 不再传值
            Assert.Contains("TrueBodyAttackGateRules.Decide( trueBodyActive, false, IsHoldingVanillaUnarmed(p))", flat);
            Assert.Contains("if (trueBodyGate == TrueBodyAttackGate.Block) return false;", flat);

            // Prefix 不再调 SoulNeedsRealHit（否则「等真实命中」语义又活了）
            string prefix = SourceLockKit.ExtractMethodBody(skill,
                "static bool Prefix(Humanoid __instance, Character target, bool secondaryAttack)");
            Assert.DoesNotContain("SoulNeedsRealHit(", prefix);

            // 真身接管门（TrueBodyInput.IsActive）对 Boss 与兽同一条：有映射 ⇒ 真身期内 true ⇒ 门必被问到
            string input = ReadCode("src/TrueBodyInput.cs");
            Assert.Contains("&& TrueBodyInputRules.MappingFor(s_soulId) != null;", input);
            foreach (string soul in new[] { "S01", "S02", "S03", "S04", "S05", "S06", "S07", "S08" })
                Assert.NotNull(TrueBodyInputRules.MappingFor(soul));
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static string Collapse(string s)
        {
            var sb = new System.Text.StringBuilder(s.Length);
            bool prevWs = false;
            foreach (char c in s)
            {
                bool ws = char.IsWhiteSpace(c);
                if (ws)
                {
                    if (!prevWs) sb.Append(' ');
                    prevWs = true;
                }
                else
                {
                    sb.Append(c);
                    prevWs = false;
                }
            }
            return sb.ToString();
        }

        private static string ReadCode(string relPath)
        {
            return SourceLockKit.StripComments(ReadRaw(relPath)).Replace("\r\n", "\n");
        }

        private static string ReadRaw(string relPath)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
