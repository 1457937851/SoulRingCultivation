using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 工坊组合摸底修复批 ⑥（report.md §11 / 尘拍板 UI 禁选）：
    //   empower × instant 必红 empower_no_payload（面板无 AttackPayload 写口）⇒ UI 下拉禁选 instant。
    //   保留 empower × projectile（TryComposeEmpowerLaunch 逆合成写 attack_payload 是唯一存活路径）。
    // ============================================================================================
    public sealed class ForgeComboFix06EmpowerInstantBanTests
    {
        private static SkillDefV3 EmpowerDef(params SkillPayloadKind[] kinds)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                CostSpirit = 10f,
                Cd = 5f,
                SkillId = "dd_custom_fix06",
                WuhunId = "W01",
                School = "强攻",
                Name = "赋能载体",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Empower,
                Empower = new SkillDefEmpowerV3
                {
                    WindowType = SkillDefWindowType.Time,
                    WindowTime = 5f,
                    WindowCount = 3,
                    TerrainMult = 1f
                }
            };
            foreach (SkillPayloadKind kind in kinds)
            {
                var p = new SkillDefPayloadV3 { Kind = kind };
                if (kind == SkillPayloadKind.Damage)
                {
                    p.Params["scale"] = "1";
                    p.Params["type"] = "slash";
                }
                else
                {
                    p.Params["stat"] = "damage_pct";
                    p.Params["value"] = "10";
                    p.Params["duration"] = "5";
                }
                def.Payloads.Add(p);
            }
            return def;
        }

        [Fact]
        public void Empower_InstantIsNotSelectable_ProjectileStays()
        {
            SkillDefV3 def = EmpowerDef(SkillPayloadKind.Damage);
            List<ForgeTriggerDeliveryBlock> blocked;
            List<string> allowed = ForgePanelLayerNav.AllowedDeliveryKinds(def, out blocked);
            Assert.DoesNotContain("instant", allowed);
            Assert.Contains("projectile", allowed);
            Assert.Contains(blocked, b => b.Delivery == "instant" && !string.IsNullOrWhiteSpace(b.Reason));
            // 矩阵仍禁 zone/chain（dash_move 是矩阵允许项，本批不动——登记为范围外发现）
            Assert.DoesNotContain("persistent_zone", allowed);
            Assert.DoesNotContain("chain_jump", allowed);
        }

        [Fact]
        public void Empower_ProjectilePathStillWritesAttackPayload()
        {
            SkillDefV3 def = EmpowerDef(SkillPayloadKind.Damage);
            Assert.True(ForgePanelLayerMap.TryWriteDeliveryKind(def, "projectile"));
            Assert.True(ForgePanelLayerNav.IsEmpowerLaunchCarrier(def));
            Assert.Equal(SkillPayloadKind.LaunchProjectile, def.Empower.AttackPayload.Kind);
            Assert.Equal("projectile", ForgePanelLayerMap.ResolveDeliveryKind(def));

            List<ForgeTriggerDeliveryBlock> blocked;
            List<string> allowed = ForgePanelLayerNav.AllowedDeliveryKinds(def, out blocked);
            Assert.Contains("projectile", allowed);
            Assert.DoesNotContain("instant", allowed);
        }

        [Fact]
        public void Empower_WithoutSingleDamageBlock_BothBlockedWithReasons()
        {
            SkillDefV3 buffOnly = EmpowerDef(SkillPayloadKind.ApplyBuff);
            List<ForgeTriggerDeliveryBlock> blocked;
            List<string> allowed = ForgePanelLayerNav.AllowedDeliveryKinds(buffOnly, out blocked);
            Assert.DoesNotContain("instant", allowed);
            Assert.DoesNotContain("projectile", allowed);
            Assert.Contains(blocked, b => b.Delivery == "instant" && !string.IsNullOrWhiteSpace(b.Reason));
            Assert.Contains(blocked, b => b.Delivery == "projectile" && !string.IsNullOrWhiteSpace(b.Reason));

            SkillDefV3 two = EmpowerDef(SkillPayloadKind.Damage, SkillPayloadKind.Damage);
            allowed = ForgePanelLayerNav.AllowedDeliveryKinds(two, out blocked);
            Assert.DoesNotContain("projectile", allowed);
            Assert.DoesNotContain("instant", allowed);
        }

        [Fact]
        public void OtherTriggers_StillAllowInstant()
        {
            foreach (string trigger in new[] { "instant", "channel_hold", "reactive_window" })
            {
                var def = new SkillDefV3
                {
                    Kind = SkillDefKind.Active,
                    CostSpirit = 10f,
                    Cd = 5f,
                    SkillId = "dd_custom_fix06b",
                    WuhunId = "W01",
                    School = "强攻",
                    Name = "非赋能",
                    Targeting = SkillTargeting.Self,
                    Delivery = trigger == "instant" ? SkillDelivery.Instant
                        : trigger == "channel_hold" ? SkillDelivery.ChannelHold : SkillDelivery.Instant
                };
                if (trigger == "reactive_window") def.DeliveryParams["reactive_window"] = "1";
                List<ForgeTriggerDeliveryBlock> blocked;
                List<string> allowed = ForgePanelLayerNav.AllowedDeliveryKinds(def, out blocked);
                Assert.Contains("instant", allowed);
            }
        }
    }
}
