using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// m14 S04 片 1：冰霜龙母「IceBlocker 冰障 + 咆哮」两条原版对齐的真源锁（纯 Core，零 Unity）。
    ///
    /// 锁什么：
    /// <list type="number">
    /// <item><b>常量锁</b>：IceBlocker / dragon_ice_projectile / S04 / sfx_dragon_scream 四个原版名 +
    ///   冰障上限 + 咆哮音量音高，全是 Core 出厂常量（宿主层不得再抄一份字面量）。</item>
    /// <item><b>孵化门控真值表</b>：<c>ShouldSpawnOnHit</c> 只认「机制层造型覆写 == dragon_ice_projectile
    ///   且施法者 soulId == S04」；CSV prefab 键（override 为空）、S08 冰霜巨人（借同一行 S04_A04）、
    ///   其它原版投射物造型都必须为假 —— 这是本片唯一的高危误伤点。</item>
    /// <item><b>寿命单源锁</b>：冰障 TTL **复用** <see cref="BossMechanicRules.ClampObstacleTtl"/>（6~8s），
    ///   本文件禁第二份 6/8 字面量；默认取上限 8s（原版冰障永不过期，mod 必须给寿命才守得住零持久 ZDO）。</item>
    /// <item><b>咆哮档锁</b>：S04_roar → sfx_dragon_scream + (emote_roar, attack_taunt)，未登记键零演出；
    ///   音量/音高钳制边界。</item>
    /// <item><b>接线锁（Core 侧）</b>：S04 机制表确有 S04_roar（Shake 载体、不震屏）、真身映射槽 4 确实是
    ///   这个机制键、且槽 1/2/3 原位不动（不许挤占）。</item>
    /// </list>
    /// 宿主层（DdPrimitiveProjectile 孵化、IceBlocker 生命周期、音效/动画播放）的源码锁在
    /// <c>S04IceBlockerRoarWiringLockTests</c>。
    /// </summary>
    public sealed class S04IceBlockerRoarRulesTests
    {
        // ============================================================================================
        // ① 常量锁
        // ============================================================================================

        [Fact]
        public void IceBlockerPrefabName_IsVanillaObstacle()
        {
            // 取证：IceBlocker 是障碍不是单位（Destructible HP10 + StaticPhysics + persistent=1 的 ZNetView
            // + 子物件 Capsule 碰撞），因此它只能走障碍范式，绝不可真单位化。
            Assert.Equal("IceBlocker", DragonIceBlockerRules.PrefabName);
        }

        [Fact]
        public void IceProjectilePrefab_IsVanillaIceball()
        {
            Assert.Equal("dragon_ice_projectile", DragonIceBlockerRules.IceProjectilePrefab);
        }

        [Fact]
        public void DragonMotherSoulId_IsS04()
        {
            Assert.Equal("S04", DragonIceBlockerRules.SoulId);
        }

        [Fact]
        public void MaxActivePerCaster_IsEight()
        {
            // 一轮冰晶弹幕 7 发（S04_volley VolleyCount=7）全命中 + 1 件余量。
            Assert.Equal(8, DragonIceBlockerRules.MaxActivePerCaster);
            Assert.Equal(7, BossMechanicRules.ClampVolleyCount(VolleyCountOf("S04_volley")));
        }

        [Fact]
        public void RoarSoundPrefab_IsVanillaDragonScream()
        {
            Assert.Equal("sfx_dragon_scream", BossRoarRules.DragonRoarSoundPrefab);
        }

        [Fact]
        public void RoarAnimTriggers_AreCloneTauntThenPlayerEmote()
        {
            Assert.Equal("emote_roar", BossRoarRules.PlayerRoarTrigger);
            Assert.Equal("attack_taunt", BossRoarRules.CloneRoarTrigger);

            BossRoarProfile p = BossRoarRules.RoarFor(BossRoarRules.DragonRoarKey);
            Assert.True(p.Enabled);
            Assert.Equal(2, p.AnimTriggers.Count);
            // 攻讦 1（三审 G1/V1）：真身期克隆体先命中（玩家本体模型被隐藏，打在其骨架上屏幕无变化），
            // 非真身无克隆体才回落到玩家人形 emote_roar。本条曾把错序（玩家在前）锁成意图，已反转。
            Assert.Equal(BossRoarRules.CloneRoarTrigger, p.AnimTriggers[0]);
            Assert.Equal(BossRoarRules.PlayerRoarTrigger, p.AnimTriggers[1]);
        }

        [Fact]
        public void RoarClamps_AreForwardedToSkillCastVisualRulesSingleSource()
        {
            // 三审 V5 互锁：BossRoarRules 的钳制必须与远端演出同一单源（转发而非重写），
            // 在采样网格上逐点逐值相等；任何一边私改上下界都会在这里红。
            float[] samples = { float.NaN, -5f, -1f, 0f, 0.05f, 0.1f, 0.5f, 1f, 2f, 3f, 4f, 100f };
            for (int i = 0; i < samples.Length; i++)
            {
                float v = samples[i];
                Assert.Equal(SkillCastVisualRules.ClampVolume(v), BossRoarRules.ClampVolume(v), 6);
                Assert.Equal(SkillCastVisualRules.ClampPitch(v), BossRoarRules.ClampPitch(v), 6);
            }
        }

        // ============================================================================================
        // ② 孵化门控真值表（高危误伤点）
        // ============================================================================================

        [Theory]
        [InlineData("dragon_ice_projectile", "S04", true)]   // 真身 S04 槽1 冰晶弹幕：命中孵化
        // ↓ 以下全为假：机制层造型不是冰球 / 不是机制层（CSV prefab 键）/ 施法者不是龙母
        [InlineData("", "S04", false)]                       // CSV prefab 键路径（override 恒空）
        [InlineData(null, "S04", false)]
        [InlineData("projectile_beam", "S04", false)]        // 其它原版投射物造型
        [InlineData("gdking_root_projectile", "S04", false)]
        [InlineData("dragon_ice_projectile", "S08", false)]  // S08 冰霜巨人（借 S04_A04 同一行，不得产冰障）
        [InlineData("dragon_ice_projectile", "S07", false)]
        [InlineData("dragon_ice_projectile", "", false)]
        [InlineData("dragon_ice_projectile", null, false)]
        [InlineData("Dragon_Ice_Projectile", "S04", false)]  // 大小写不同不算命中（prefab 名精确匹配）
        [InlineData(" dragon_ice_projectile", "S04", false)] // 带空格脏值不算命中
        public void ShouldSpawnOnHit_OnlyMechanicIceballFromDragonMother(string prefabOverride, string soulId, bool expected)
        {
            Assert.Equal(expected, DragonIceBlockerRules.ShouldSpawnOnHit(prefabOverride, soulId));
        }

        [Fact]
        public void VolleyFan_ForS04_ReallyUsesTheVanillaIceballPrefab()
        {
            // 门控的另一半事实：S04_volley 的机制档造型必须真的是 dragon_ice_projectile，
            // 否则孵化判据永远为假（= 写了没人消费的断环）。
            BossVolleyFanProfile fan = BossMechanicRules.VolleyFanProfileFor("S04_volley");
            Assert.True(fan.Enabled);
            Assert.Equal(DragonIceBlockerRules.IceProjectilePrefab, fan.ProjectilePrefab);
        }

        [Fact]
        public void VolleyFan_OtherKeys_DoNotUseTheIceballPrefab()
        {
            // 反向锁：别的齐射档不得冒用冰球造型（否则会连带产出冰障）。
            foreach (string key in new[] { "S01_volley", "S05_volley", "S02_volley", "S08_spikerain", "S04_obstacle", "" })
            {
                Assert.NotEqual(DragonIceBlockerRules.IceProjectilePrefab,
                    BossMechanicRules.VolleyFanProfileFor(key).ProjectilePrefab);
            }
        }

        // ============================================================================================
        // ③ 寿命单源锁（复用障碍族 6~8s 钳制，禁第二份字面量）
        // ============================================================================================

        [Fact]
        public void TtlSeconds_EqualsObstacleClampAtMax()
        {
            Assert.Equal(BossMechanicRules.MaxObstacleTtlSeconds, DragonIceBlockerRules.TtlSeconds, 3);
            Assert.Equal(8f, DragonIceBlockerRules.TtlSeconds, 3);
            // 同源：把它喂回障碍钳制口径，结果必须逐位不变（证明本属性不是平行实现）
            Assert.Equal(BossMechanicRules.ClampObstacleTtl(DragonIceBlockerRules.TtlSeconds),
                DragonIceBlockerRules.TtlSeconds, 3);
        }

        [Theory]
        [InlineData(6f, 6f)]
        [InlineData(8f, 8f)]
        [InlineData(1f, 6f)]    // 低于下限 → 抬到 6
        [InlineData(60f, 8f)]   // 高于上限 → 压到 8
        [InlineData(0f, 7f)]    // 未配置 → 障碍族默认 7（同一份回落语义）
        public void TtlClock_IsTheObstacleFamilyClamp(float requested, float expected)
        {
            Assert.Equal(expected, BossMechanicRules.ClampObstacleTtl(requested), 3);
        }

        [Fact]
        public void MaxActive_IsAFixedFactoryConstant_ReadDirectlyByRuntime()
        {
            // 三审 V7：上限是出厂常量（非可配值，1.0 前不加 cfg）⇒ 运行时直读，不再提供恒等自钳函数。
            // 本锁兼作「别把 ClampMaxActive 这类恒等层加回来」的刹车：Core 侧只暴露上限值，钳制层不存在。
            Assert.Equal(8, DragonIceBlockerRules.MaxActivePerCaster);
            Assert.Null(typeof(DragonIceBlockerRules).GetMethod("ClampMaxActive",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static));
        }

        [Fact]
        public void GroundSnapDistances_ArePositiveAndSane()
        {
            Assert.True(DragonIceBlockerRules.GroundSnapLiftMeters > 0f);
            Assert.True(DragonIceBlockerRules.GroundSnapDropMeters > DragonIceBlockerRules.GroundSnapLiftMeters);
        }

        // ============================================================================================
        // ④ 咆哮档锁
        // ============================================================================================

        [Fact]
        public void RoarFor_S04Key_IsEnabledWithVanillaSound()
        {
            BossRoarProfile p = BossRoarRules.RoarFor("S04_roar");
            Assert.True(p.Enabled);
            Assert.Equal("sfx_dragon_scream", p.SoundPrefab);
            Assert.Equal(1f, p.Volume, 3);
            Assert.Equal(1f, p.Pitch, 3);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("S04_volley")]    // 齐射不是咆哮
        [InlineData("S04_obstacle")]
        [InlineData("S02_obstacle")]  // 其它 Boss 的机制键当前没有咆哮档（S02 咆哮仍挂缺口）
        [InlineData("s04_roar")]      // 大小写不同不算登记
        public void RoarFor_OtherKeys_AreDisabled(string key)
        {
            Assert.False(BossRoarRules.RoarFor(key).Enabled);
            Assert.False(BossRoarRules.HasRoar(key));
        }

        [Theory]
        [InlineData(1f, 1f)]
        [InlineData(0f, 0f)]
        [InlineData(2f, 1f)]      // 超上限 → 压到 1
        [InlineData(-1f, 0f)]     // 负值 → 0（静音）
        [InlineData(float.NaN, 1f)]
        public void ClampVolume_BoundsZeroToOne(float requested, float expected)
        {
            Assert.Equal(expected, BossRoarRules.ClampVolume(requested), 3);
        }

        [Theory]
        [InlineData(1f, 1f)]
        [InlineData(0.5f, 0.5f)]
        [InlineData(0f, 1f)]      // 非正 → 回落 1
        [InlineData(-2f, 1f)]
        [InlineData(9f, 3f)]      // 超上限 → 3（与 SkillSounds 播放侧同钳制口径）
        [InlineData(float.NaN, 1f)]
        public void ClampPitch_BoundsToSkillSoundsRange(float requested, float expected)
        {
            Assert.Equal(expected, BossRoarRules.ClampPitch(requested), 3);
        }

        // ============================================================================================
        // ⑤ 接线锁（Core 侧）：机制表 + 真身映射槽 4
        // ============================================================================================

        [Fact]
        public void S04_MechanicTable_ContainsRoarAsNonShakingShake()
        {
            bool found = false;
            foreach (BossMechanicSpec spec in BossMechanicRules.MechanicFor("S04"))
            {
                if (spec.Key != BossRoarRules.DragonRoarKey) continue;
                found = true;
                Assert.Equal(BossMechanicKind.Shake, spec.Kind);                       // 零新枚举：挂既有载体
                Assert.Equal(BossMechanicRules.ShakeNone, spec.ShakeStrength, 3);     // 原版 taunt 无屏震
                Assert.Equal(0, spec.VolleyCount);
                Assert.Equal(0f, spec.ObstacleTtlSeconds, 3);
                Assert.Equal(0, spec.SummonCap);
            }
            Assert.True(found, "S04 机制表里必须有 " + BossRoarRules.DragonRoarKey);
        }

        [Fact]
        public void S04_Slot4_IsRoarMechanic_AndOtherSlotsStayPut()
        {
            var slot4 = TrueBodyInputRules.SlotBinding("S04", 4);
            Assert.NotNull(slot4);
            Assert.True(slot4.Value.IsMechanic, "S04 槽4 应为机制位");
            Assert.Equal(BossRoarRules.DragonRoarKey, slot4.Value.MechanicKey);
            Assert.Equal("龙吼", slot4.Value.ActionName);
            Assert.Null(slot4.Value.SkillId);            // 咆哮无 CSV 载体、无借用
            Assert.False(slot4.Value.IsApproximate);
            Assert.Null(TrueBodyInputRules.SlotSkill("S04", 4)); // 旧 SlotSkill 视角仍是 null（03 契约不破）

            // 前 3 槽原位不动（不许挤占）：槽1 冰晶弹幕 / 槽2 霜翼俯冲 / 槽3 冰锥
            Assert.Equal("S04_volley", TrueBodyInputRules.SlotMechanicKey("S04", 1));
            Assert.Equal("S04_A08a", TrueBodyInputRules.SlotBinding("S04", 2).Value.SkillId);
            Assert.Equal("S04_obstacle", TrueBodyInputRules.SlotMechanicKey("S04", 3));

            // 槽 5/6 仍空（本次只用到槽 4）
            Assert.Null(TrueBodyInputRules.SlotMechanicKey("S04", 5));
            Assert.Null(TrueBodyInputRules.SlotMechanicKey("S04", 6));
        }

        [Fact]
        public void Slot4Overload_DoesNotLeakToOtherSouls()
        {
            // 只有 S04 用到槽 4 重载；其余武魂的槽 4 必须仍是纯缺口。
            // m14-s06 合入同步：S06 蜂后经 Put6 合法启用槽 4/5（穿刺/酸液，尘裁决在案）⇒ 豁免 S06；
            // m16 同步：S08 冰霜之王也用满槽 4~6（拳震/乱舞/冲撞）⇒ 一并豁免；
            // 不变量收窄为「其余 27 只的槽 4 仍是纯缺口」（S06/S08 自身槽位面由 TrueBodyInputMechanicTests /
            // QueenWaveWiringLockTests / FrozenKingSkillRulesTests 钉住，豁免不留盲区）。
            foreach (string soul in TrueBodyInputRules.MappedSouls)
            {
                if (soul == "S04" || soul == "S06" || soul == "S08") continue;
                Assert.Null(TrueBodyInputRules.SlotMechanicKey(soul, 4));
                Assert.Null(TrueBodyInputRules.SlotSkill(soul, 4));
            }
        }

        [Fact]
        public void RoarMechanicKey_IsNotAlsoRegisteredInOtherMechanicProfiles()
        {
            // 防「同语义两处各写」：咆哮键不得同时是扇形齐射 / 原版光束 / 根刺弹幕 / 陨石档的启用键。
            Assert.False(BossMechanicRules.VolleyFanProfileFor(BossRoarRules.DragonRoarKey).Enabled);
            Assert.False(VanillaBeamRules.BeamProfileFor(BossRoarRules.DragonRoarKey).Enabled);
            Assert.False(RootBarrageRules.RootBarrageProfileFor(BossRoarRules.DragonRoarKey).Enabled);
            Assert.False(BossMechanicRules.MeteorProfileFor(BossRoarRules.DragonRoarKey).Enabled);
            Assert.False(BossMechanicRules.VolleyUsesLightningStrike(BossRoarRules.DragonRoarKey));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static int VolleyCountOf(string mechanicKey)
        {
            foreach (BossMechanicSpec spec in BossMechanicRules.MechanicFor("S04"))
            {
                if (spec.Key == mechanicKey) return spec.VolleyCount;
            }
            return 0;
        }
    }
}
