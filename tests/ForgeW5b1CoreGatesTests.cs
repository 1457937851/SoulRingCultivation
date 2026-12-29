using System;
using System.Collections.Generic;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 片 5b-1 Core 接线闸补全（N1~N6）xUnit 锁
    //   N1 empower×projectile→instant 逆分解 API（禁静默 no-op）
    //   N2 empower×projectile 读侧逆映射单源（launch 词表）+ 写侧对称
    //   N3 TryComposeEmpowerLaunch execute 中性化钉值
    //   N4 hp_threshold 0 语义=关（与 meta 滑杆 min=0 对齐）
    //   N5 簇 A 入口纪律：非 low_hp 窗口禁重构 / 控件可用谓词
    //   N6 EmpowerMaxEffectBlocks 单源 + VerbatimExtraKeys 计数锁
    //
    // 本类只读静态表 + 自建定义，不消费进程级静态账本 ⇒ 不挂 [Collection]。
    // ============================================================================================
    public class ForgeW5b1CoreGatesTests
    {
        // ---------------- N1 逆分解 ----------------

        [Fact]
        public void N1_WriteDeliveryKind_Instant_DecomposesLaunchPayloadIntoDamageBlock()
        {
            SkillDefV3 def = EmpowerLaunchDef();

            Assert.True(ForgePanelLayerMap.TryWriteDeliveryKind(def, "instant"));

            // 载体投影不再说谎：读侧立刻回到 instant
            Assert.Equal("instant", ForgePanelLayerMap.ResolveDeliveryKind(def));
            Assert.Null(def.Empower.AttackPayload);
            Assert.Single(def.Payloads);
            Assert.Equal(SkillPayloadKind.Damage, def.Payloads[0].Kind);
            Assert.Equal("2.4", def.Payloads[0].Params["scale"]);
            Assert.Equal("slash", def.Payloads[0].Params["type"]);

            // launch 词表里的载体参数回写到 delivery_params（radius→hit_radius；不猜键）
            Assert.Equal("35", def.DeliveryParams["speed"]);
            Assert.Equal("2.5", def.DeliveryParams["hit_radius"]);
            Assert.Equal("1", def.DeliveryParams["pierce"]);
        }

        [Fact]
        public void N1_WriteDeliveryKind_Instant_IsNotSilentNoOp_WhenPayloadEmptyAndNotLaunch()
        {
            // 非 launch 载荷（apply_buff）本来就不构成 projectile 载体 ⇒ 写 instant 是合法幂等，不动数据
            SkillDefV3 def = EmpowerLaunchDef();
            def.Empower.AttackPayload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            int before = def.Payloads.Count;

            Assert.True(ForgePanelLayerMap.TryWriteDeliveryKind(def, "instant"));
            Assert.NotNull(def.Empower.AttackPayload); // 没有越权删用户的 buff 载荷
            Assert.Equal(before, def.Payloads.Count);
            Assert.Equal("instant", ForgePanelLayerMap.ResolveDeliveryKind(def));
        }

        [Fact]
        public void N1_Decompose_RefusesWhenPayloadsNotEmpty()
        {
            SkillDefV3 def = EmpowerLaunchDef();
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Summon });
            string error;

            Assert.False(ForgePanelLayerMap.TryDecomposeEmpowerLaunch(def, out error));
            Assert.False(string.IsNullOrEmpty(error));
            // 失败不得半写：launch 载荷与 payloads 均原样
            Assert.NotNull(def.Empower.AttackPayload);
            Assert.Single(def.Payloads);
        }

        [Fact]
        public void N1_WriteDeliveryKind_Projectile_ComposesFromSingleDamageBlock_AndFailsLoudlyOtherwise()
        {
            SkillDefV3 def = EmpowerLaunchDef();
            def.Empower.AttackPayload = null; // 组合前必须无 launch 载荷（幂等分支会短路）
            def.Payloads.Add(DamageBlock("1.5", "pierce"));

            Assert.True(ForgePanelLayerMap.TryWriteDeliveryKind(def, "projectile"));
            Assert.Equal("projectile", ForgePanelLayerMap.ResolveDeliveryKind(def));
            Assert.Empty(def.Payloads);
            Assert.Equal("launch_projectile",
                SkillV2Enums.ToWire(def.Empower.AttackPayload.Kind));

            // 幂等
            Assert.True(ForgePanelLayerMap.TryWriteDeliveryKind(def, "projectile"));

            // 不恰一个 damage 块 ⇒ false（不是静默）
            SkillDefV3 two = EmpowerLaunchDef();
            two.Empower.AttackPayload = null;
            two.Payloads.Add(DamageBlock("1", "slash"));
            two.Payloads.Add(DamageBlock("1", "slash"));
            Assert.False(ForgePanelLayerMap.TryWriteDeliveryKind(two, "projectile"));
        }

        [Fact]
        public void N1_WriteDeliveryKind_Empower_RejectsZoneAndChain()
        {
            SkillDefV3 def = EmpowerLaunchDef();
            Assert.False(ForgePanelLayerMap.TryWriteDeliveryKind(def, "persistent_zone"));
            Assert.False(ForgePanelLayerMap.TryWriteDeliveryKind(def, "chain_jump"));
        }

        // ---------------- N2 读侧逆映射单源 ----------------

        [Fact]
        public void N2_ReadProjectileParams_FromEmpowerLaunchVocabulary()
        {
            SkillDefV3 def = EmpowerLaunchDef();

            Assert.Equal("35", Read(def, ForgeFieldMetaTable.LayerDeliveryProjectile, "speed"));
            Assert.Equal("2.5", Read(def, ForgeFieldMetaTable.LayerDeliveryProjectile, "hit_radius"));
            Assert.Equal("1", Read(def, ForgeFieldMetaTable.LayerDeliveryProjectile, "pierce"));
            // 未逆映射键不猜路径
            string ignored;
            Assert.False(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerDeliveryProjectile, "spawn_height", out ignored));
            Assert.False(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerDeliveryProjectile, "splash_radius", out ignored));
        }

        [Fact]
        public void N2_WriteProjectileParams_GoesIntoLaunchParams_NotDeliveryParams()
        {
            SkillDefV3 def = EmpowerLaunchDef();

            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerDeliveryProjectile, "speed", "48"));
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerDeliveryProjectile, "hit_radius", "3"));
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerDeliveryProjectile, "pierce", "0"));

            Assert.Equal("48", def.Empower.AttackPayload.Params["speed"]);
            Assert.Equal("3", def.Empower.AttackPayload.Params["radius"]);
            Assert.Equal("0", def.Empower.AttackPayload.Params["pierce"]);
            // 不得偷偷落 delivery_params（切回 instant 会变幽灵载体参数）
            Assert.False(def.DeliveryParams.ContainsKey("speed"));
            Assert.False(def.DeliveryParams.ContainsKey("hit_radius"));
            Assert.Equal("48", Read(def, ForgeFieldMetaTable.LayerDeliveryProjectile, "speed"));
        }

        // ---------------- N3 execute 中性化 ----------------

        [Fact]
        public void N3_Compose_PinsScaleToNeutral_WhenDamageBlockIsExecute()
        {
            SkillDefV3 def = EmpowerLaunchDef();
            var damage = DamageBlock("2.6", "slash");
            damage.Params["execute"] = "1";
            def.Payloads.Add(damage);

            Assert.True(ForgePanelLayerMap.TryComposeEmpowerLaunch(def, out _));
            Assert.Equal("1", def.Empower.AttackPayload.Params["scale"]);
            Assert.Equal("slash", def.Empower.AttackPayload.Params["type"]);
        }

        [Fact]
        public void N3_Compose_KeepsScale_WhenDamageBlockIsNotExecute()
        {
            SkillDefV3 def = EmpowerLaunchDef();
            def.Payloads.Add(DamageBlock("2.6", "slash"));

            Assert.True(ForgePanelLayerMap.TryComposeEmpowerLaunch(def, out _));
            Assert.Equal("2.6", def.Empower.AttackPayload.Params["scale"]);
        }

        // ---------------- N4 hp_threshold 0 = 关 ----------------

        [Fact]
        public void N4_HpThresholdZero_TurnsExecuteOff()
        {
            SkillDefV3 def = ExecuteDef();
            Assert.True(ForgePanelLayerMap.IsExecuteWindowActive(def));

            Assert.True(ForgePanelLayerMap.TryWriteExecuteHpThreshold(def, "0"));
            Assert.False(def.FinisherWindow.Execute);
            Assert.False(ForgePanelLayerMap.IsExecuteWindowActive(def));
            // F12（D27 item11）：0 = 关 ⇒ TryWriteExecuteToggle(false) 同时写 Enabled=false（语义变更非放宽）；
            // 其余键 verbatim（D1）
            Assert.False(def.FinisherWindow.Enabled);
            Assert.Equal(SkillFinisherTrigger.LowHp, def.FinisherWindow.Trigger);
            Assert.Equal(0.2f, def.FinisherWindow.HpThreshold, 3);
            Assert.Equal(2f, def.FinisherWindow.Multiplier, 3);
        }

        [Fact]
        public void N4_HpThresholdBounds_StillEnforced()
        {
            SkillDefV3 def = ExecuteDef();
            Assert.True(ForgePanelLayerMap.TryWriteExecuteHpThreshold(def, "0.25"));
            Assert.Equal(0.25f, def.FinisherWindow.HpThreshold, 3);
            Assert.False(ForgePanelLayerMap.TryWriteExecuteHpThreshold(def, "0.45")); // > 0.3 帽
            Assert.Equal(0.25f, def.FinisherWindow.HpThreshold, 3);
        }

        // ---------------- N5 非 low_hp 窗口不可重构 ----------------

        [Fact]
        public void N5_ToggleOn_RefusesToRewriteStaggeredWindow()
        {
            SkillDefV3 def = ExecuteDef();
            def.FinisherWindow.Trigger = SkillFinisherTrigger.Staggered;
            def.FinisherWindow.Execute = false;

            Assert.False(ForgePanelLayerMap.TryWriteExecuteToggle(def, true));
            Assert.Equal(SkillFinisherTrigger.Staggered, def.FinisherWindow.Trigger);
            Assert.False(def.FinisherWindow.Execute);
            Assert.False(ForgePanelLayerMap.IsExecuteControlAvailable(def));
        }

        [Fact]
        public void N5_ToggleViaTryWrite_RespectsGuard()
        {
            SkillDefV3 def = ExecuteDef();
            def.FinisherWindow.Trigger = SkillFinisherTrigger.Either;
            def.FinisherWindow.Execute = false;

            Assert.False(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectDamage, "execute", "1"));
            Assert.Equal(SkillFinisherTrigger.Either, def.FinisherWindow.Trigger);
        }

        [Fact]
        public void N5_ControlAvailable_ForLowHpOrNoWindow()
        {
            Assert.True(ForgePanelLayerMap.IsExecuteControlAvailable(new SkillDefV3()));
            Assert.True(ForgePanelLayerMap.IsExecuteControlAvailable(ExecuteDef()));
        }

        // ---------------- N6 单源 + 计数锁 ----------------

        [Fact]
        public void N6_EmpowerMaxEffectBlocks_IsSingleSourced()
        {
            Assert.Equal(1, ForgePanelLayerMap.EmpowerMaxEffectBlocks);
            Assert.Equal(ForgeTriggerDeliveryMatrix.EmpowerMaxEffectBlocks, ForgePanelLayerMap.EmpowerMaxEffectBlocks);
        }

        [Fact]
        public void N6_VerbatimExtraKeys_CountIsEleven()
        {
            // D1 表外存量键清单规模锁（新增/删除条目必须显式改本断言 = 一次裁决）
            // 批 C P3b（toggle 单源）：toggle_origin 从本表**摘除**（升为 delivery.zone meta 行）⇒ 19 → 18。
            // 退役批·R2b（死键清）：inverse_target_scale 退役支整条清（键面/迁移/落种/verbatim 留口）⇒ 18 → 17。
            // 退役批·R3b（只读 pile 机制删）：crowd_scale_pct / crowd_max_pct / damage.flat /
            //   delivery_params.follow_caster / delivery_params.drain_per_sec 五条**随机制删** ⇒ 17 → 12
            //   （17 − 5 = 12；独立复算，禁抄预估值）。
            // 区域跟随恢复批（zone-follow）：follow_caster 恢复为 delivery.zone meta 行（仍不在本表外键清单）。
            // 退役批·R3c（医域机制删）：heal_resource.zone_duration 的「命中落点持续回复领域」机制已整删
            //   ⇒ 表外只读条目随机制删（同 R3b crowd/flat 先例）⇒ 12 → 11（12 − 1 = 11；独立复算）。
            Assert.Equal(11, ForgePanelLayerMap.VerbatimExtraKeys.Count);
            // 翻面负锁：退役键不得再以「保留中」身份出现在表外键清单里
            Assert.DoesNotContain(ForgePanelLayerMap.VerbatimExtraKeys, k => k.Key == "inverse_target_scale");
            Assert.DoesNotContain(ForgePanelLayerMap.VerbatimExtraKeys, k => k.Key == "crowd_scale_pct");
            Assert.DoesNotContain(ForgePanelLayerMap.VerbatimExtraKeys, k => k.Key == "crowd_max_pct");
            Assert.DoesNotContain(ForgePanelLayerMap.VerbatimExtraKeys, k => k.Key == "flat");
            Assert.DoesNotContain(ForgePanelLayerMap.VerbatimExtraKeys, k => k.Key == "follow_caster");
            Assert.DoesNotContain(ForgePanelLayerMap.VerbatimExtraKeys, k => k.Key == "drain_per_sec");
            Assert.DoesNotContain(ForgePanelLayerMap.VerbatimExtraKeys, k => k.Key == "zone_duration");
            // 保留面仍在册（A5 max_stacks/scale、mark 族、heal/cleanse radius、refresh）
            // R3c：zone_duration 已随医域机制删（翻面负锁见上一行）；heal radius（W07 payload 例外活键）仍在。
            foreach (string kept in new[] { "mark", "mark_blast_flat", "max_stacks", "scale", "refresh" })
            {
                Assert.Contains(ForgePanelLayerMap.VerbatimExtraKeys, k => k.Key == kept);
            }
            Assert.Contains(ForgePanelLayerMap.VerbatimExtraKeys, k => k.Owner == "heal_resource" && k.Key == "radius");
        }

        [Fact]
        public void N6_ExtraTargetAndDeliveryKeys_SurviveMetaWrites()
        {
            // D1 变异靶（数据层）：写 meta 键时存量表外键必须幸存（技能其他部分仍可编辑）。
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "w5b1_d1_probe" };
            def.TargetParams["inner_radius"] = "1.5";
            def.TargetParams["max_targets"] = "4";
            def.DeliveryParams["toggle_origin"] = "1";
            def.DeliveryParams["delay"] = "0.2";

            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerTarget, "kind", "allies_radius"));
            Assert.Equal("1.5", def.TargetParams["inner_radius"]);
            Assert.Equal("4", def.TargetParams["max_targets"]);
            Assert.Equal("target", def.TargetParams["center"]); // S1 自动补圆点

            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerDeliveryCommon, "kind", "persistent_zone"));
            Assert.Equal("1", def.DeliveryParams["toggle_origin"]);
            Assert.Equal("0.2", def.DeliveryParams["delay"]);
        }

        [Fact]
        public void N6_VerbatimExtraKeys_CoverPoisonFamilyOnly()
        {
            // 退役批·R3b：crowd 双键与 damage.flat 的机制已删 ⇒ 不再登记为表外只读键（翻面负锁）。
            Assert.False(ForgePanelLayerMap.IsVerbatimExtraPayloadKey("apply_buff", "crowd_scale_pct"));
            Assert.False(ForgePanelLayerMap.IsVerbatimExtraPayloadKey("apply_buff", "crowd_max_pct"));
            Assert.False(ForgePanelLayerMap.IsVerbatimExtraPayloadKey("damage", "flat"));
            // mark 族（G23 保留面）仍在册
            Assert.True(ForgePanelLayerMap.IsVerbatimExtraPayloadKey("apply_debuff", "mark_blast_flat"));
            Assert.False(ForgePanelLayerMap.IsVerbatimExtraPayloadKey("damage", "scale"));
        }

        // ---------------- 构造助手 ----------------

        private static SkillDefV3 EmpowerLaunchDef()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "w5b1_empower_probe",
                WuhunId = "W01",
                Name = "附带探针",
                Delivery = SkillDelivery.Empower,
                Empower = new SkillDefEmpowerV3
                {
                    WindowType = SkillDefWindowType.Time,
                    WindowTime = 5f,
                    WindowCount = 3,
                    TerrainMult = 1f,
                    AttackPayload = new SkillDefPayloadV3
                    {
                        Kind = SkillPayloadKind.LaunchProjectile
                    }
                }
            };
            def.Empower.AttackPayload.Params["direction"] = "auto";
            def.Empower.AttackPayload.Params["scale"] = "2.4";
            def.Empower.AttackPayload.Params["type"] = "slash";
            def.Empower.AttackPayload.Params["speed"] = "35";
            def.Empower.AttackPayload.Params["radius"] = "2.5";
            def.Empower.AttackPayload.Params["pierce"] = "1";
            return def;
        }

        private static SkillDefPayloadV3 DamageBlock(string scale, string type)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            p.Params["scale"] = scale;
            p.Params["type"] = type;
            return p;
        }

        private static SkillDefV3 ExecuteDef()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "w5b1_execute_probe",
                Delivery = SkillDelivery.Instant,
                FinisherWindow = new SkillDefFinisherWindowV3
                {
                    Enabled = true,
                    Trigger = SkillFinisherTrigger.LowHp,
                    Execute = true,
                    HpThreshold = 0.2f,
                    Multiplier = 2f
                }
            };
            def.Payloads.Add(DamageBlock("1", "slash"));
            return def;
        }

        private static string Read(SkillDefV3 def, string layer, string field)
        {
            string value;
            Assert.True(ForgePanelLayerMap.TryRead(def, layer, field, out value), "读失败：" + layer + "/" + field);
            return value;
        }
    }
}
