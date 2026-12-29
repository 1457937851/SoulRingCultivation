using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M2 工单 04 收口的契约缺口：形态专属投送参数（踩踏陷阱 / 弹道预设 / 引导反比缩放开关）
    // 与四个符号键（stat / resource / type / flag）的闭集词表。
    public sealed class SkillV2PrimitiveGapTests
    {
        private static string DeliveryError(SkillDelivery delivery, string raw)
        {
            SkillParamMap map;
            string error;
            bool ok = SkillParamRules.TryParseDeliveryParams(delivery, raw, out map, out error);
            return ok ? null : error;
        }

        // ---------------- 白名单与归属：新键只允许各自归属的投送形态使用 ----------------

        [Fact]
        public void DeliveryParamWhitelist_ContainsEveryNewKey()
        {
            var keys = new HashSet<string>(SkillParamRules.DeliveryParamKeys, StringComparer.Ordinal);
            // R4a：`spread_deg` 已真删，不再属于白名单（负锁见 SkillDeliveryShapeAttributionTests）
            foreach (string key in new[] { "trigger_on_enter", "tick_interval", "pattern", "splash_radius", "pierce", "inverse_target_scale" })
            {
                Assert.True(keys.Contains(key), "投送参数白名单缺少 " + key);
            }
        }

        [Fact]
        public void ExclusiveDeliveryKeys_BelongToExactlyOneDelivery()
        {
            // 新增键的归属必须是「唯一形态」，不能同时被两种 delivery 认领
            foreach (string key in SkillParamRules.DeliveryExclusiveParamKeys)
            {
                var owners = new List<SkillDelivery>();
                foreach (SkillDelivery delivery in Enum.GetValues(typeof(SkillDelivery)))
                {
                    if (SkillParamRules.IsDeliveryKeyAllowed(delivery, key)) owners.Add(delivery);
                }
                Assert.Single(owners);
            }
        }

        [Fact]
        public void PersistentZone_AcceptsTriggerOnEnterAndTickInterval()
        {
            // 踩踏陷阱模式：进入触发 + 独立脉冲间隔
            Assert.Null(DeliveryError(SkillDelivery.PersistentZone, "duration=6;radius=3;trigger_on_enter=1;tick_interval=1.5"));
            Assert.Null(DeliveryError(SkillDelivery.PersistentZone, "duration=6;trigger_on_enter=0"));
        }

        [Fact]
        public void PersistentZone_RejectsProjectileOnlyKeys()
        {
            Assert.Contains("pattern", DeliveryError(SkillDelivery.PersistentZone, "duration=6;pattern=linear"));
            Assert.Contains("spread_deg", DeliveryError(SkillDelivery.PersistentZone, "duration=6;spread_deg=30"));
            // 注：R4a 起 spread_deg 已不是合法投送键 ⇒ 上面这行仍红，但红因是「白名单无此键」而非「专属键写错形态」。
            Assert.Contains("splash_radius", DeliveryError(SkillDelivery.PersistentZone, "duration=6;splash_radius=2"));
            Assert.Contains("pierce", DeliveryError(SkillDelivery.PersistentZone, "duration=6;pierce=1"));
            // 片 4c-1（Q19 乙/B18）：`inverse_target_scale` 已退役并摘出形态专属表 ⇒ **不再有 channel_hold 专属键**，
            // 「channel-only 键写进 zone 被硬拒」这一半随退役消失；该键现在写在哪都能编译（旧定义保活，运行期零消费）。
        }

        [Fact]
        public void TriggerOnEnter_OnlyAcceptsZeroOrOne()
        {
            Assert.Contains("trigger_on_enter", DeliveryError(SkillDelivery.PersistentZone, "duration=6;trigger_on_enter=true"));
            Assert.Contains("trigger_on_enter", DeliveryError(SkillDelivery.PersistentZone, "duration=6;trigger_on_enter=2"));
        }

        [Fact]
        public void TickInterval_MustBePositive()
        {
            Assert.Contains("tick_interval", DeliveryError(SkillDelivery.PersistentZone, "duration=6;tick_interval=0"));
            Assert.Contains("tick_interval", DeliveryError(SkillDelivery.PersistentZone, "duration=6;tick_interval=-1"));
        }

        [Fact]
        public void Projectile_AcceptsPatternSpreadSplashAndPierce()
        {
            Assert.Null(DeliveryError(SkillDelivery.Projectile, "speed=22;pattern=crescent"));
            // R4a：spread_deg 已真删 ⇒ 这一行不再可写（负锁见下一条）
            Assert.Null(DeliveryError(SkillDelivery.Projectile, "speed=18;pattern=spread;count=3"));
            Assert.Null(DeliveryError(SkillDelivery.Projectile, "speed=18;pattern=splash;splash_radius=2.5"));
            Assert.Null(DeliveryError(SkillDelivery.Projectile, "speed=18;pattern=pierce;pierce=1"));
            Assert.Null(DeliveryError(SkillDelivery.Projectile, "speed=18;pattern=linear;pierce=0"));
        }

        [Fact]
        public void ProjectilePattern_OnlyAcceptsFiveWireNames()
        {
            foreach (string bad in new[] { "banana", "Linear", "crescent_moon" })
            {
                Assert.Contains("pattern", DeliveryError(SkillDelivery.Projectile, "speed=22;pattern=" + bad));
            }
        }

        [Fact]
        public void Projectile_RejectsZoneOnlyKeys()
        {
            Assert.Contains("trigger_on_enter", DeliveryError(SkillDelivery.Projectile, "speed=22;trigger_on_enter=1"));
            Assert.Contains("tick_interval", DeliveryError(SkillDelivery.Projectile, "speed=22;tick_interval=1"));
            // 同上：`inverse_target_scale` 退役后不再是专属键（见上一条测试的说明）。
        }

        [Fact]
        public void SpreadDegAndSplashRadius_MustBePositive()
        {
            Assert.Contains("spread_deg", DeliveryError(SkillDelivery.Projectile, "speed=18;spread_deg=0"));
            Assert.Contains("splash_radius", DeliveryError(SkillDelivery.Projectile, "speed=18;splash_radius=0"));
        }

        [Fact]
        public void Pierce_OnlyAcceptsZeroOrOne()
        {
            Assert.Contains("pierce", DeliveryError(SkillDelivery.Projectile, "speed=18;pierce=yes"));
        }

        [Fact]
        public void ChannelHold_AcceptsInverseTargetScaleFlag()
        {
            // 片 4c-1（Q19 乙/B18）：该键已退役（反比缩放恒 1.0），但仍在语法白名单里留口 ⇒ 旧定义照样编译，
            // 只是不再有任何效果。这条测试锁的正是「退役不等于打死旧定义」。
            Assert.Null(DeliveryError(SkillDelivery.ChannelHold, "duration=20;interval=0.5;inverse_target_scale=1"));
            Assert.Null(DeliveryError(SkillDelivery.ChannelHold, "duration=20;inverse_target_scale=0"));
        }

        [Fact]
        public void ChannelHold_RejectsZoneAndProjectileOnlyKeys()
        {
            Assert.Contains("trigger_on_enter", DeliveryError(SkillDelivery.ChannelHold, "duration=20;trigger_on_enter=1"));
            Assert.Contains("tick_interval", DeliveryError(SkillDelivery.ChannelHold, "duration=20;tick_interval=1"));
            Assert.Contains("pattern", DeliveryError(SkillDelivery.ChannelHold, "duration=20;pattern=crescent"));
            Assert.Contains("pierce", DeliveryError(SkillDelivery.ChannelHold, "duration=20;pierce=1"));
        }

        [Fact]
        public void InverseTargetScale_OnlyAcceptsZeroOrOne()
        {
            Assert.Contains("inverse_target_scale", DeliveryError(SkillDelivery.ChannelHold, "duration=20;inverse_target_scale=2"));
        }

        [Fact]
        public void OtherDeliveries_RejectAllNewExclusiveKeys()
        {
            string[] raws =
            {
                "duration=3",
                "speed=20",
                "count=2",
                "distance=8",
                "window=2"
            };
            SkillDelivery[] deliveries =
            {
                SkillDelivery.Instant, SkillDelivery.Projectile,
                SkillDelivery.ChainJump, SkillDelivery.DashMove, SkillDelivery.ReactiveWindow
            };
            foreach (SkillDelivery delivery in deliveries)
            {
                foreach (string key in SkillParamRules.DeliveryExclusiveParamKeys)
                {
                    if (SkillParamRules.IsDeliveryKeyAllowed(delivery, key)) continue;
                    string raw = (delivery == SkillDelivery.Instant ? "" : raws[Array.IndexOf(deliveries, delivery)] + ";") + key + "=1";
                    string error = DeliveryError(delivery, raw);
                    Assert.NotNull(error);
                    Assert.Contains(key, error);
                }
            }
        }

        // ---------------- 四个符号键的闭集词表 ----------------

        [Fact]
        public void CleanseVocabulary_IsClosedSetOfFiveScopes()
        {
            // 片 4c-2（Q16/C11）：追加 control / dot 两档（按**效果性质**，与前三词的「谁产生的」维度正交）。
            // 前三词与序数逐字不动（换包边界：旧端收到 3/4 走 Enum.IsDefined 判越界后丢弃）。
            Assert.Equal(new[] { "all", "custom", "vanilla", "control", "dot" }, SkillCleanseVocabulary.Names);
            SkillCleanseScope scope;
            Assert.True(SkillCleanseVocabulary.TryParse("vanilla", out scope));
            Assert.Equal(SkillCleanseScope.Vanilla, scope);
            Assert.True(SkillCleanseVocabulary.TryParse("custom", out scope));
            Assert.Equal(SkillCleanseScope.Custom, scope);
            Assert.True(SkillCleanseVocabulary.TryParse("all", out scope));
            Assert.Equal(SkillCleanseScope.All, scope);
            Assert.False(SkillCleanseVocabulary.TryParse("poison", out scope));
            Assert.False(SkillCleanseVocabulary.TryParse("Vanilla", out scope));
            Assert.False(SkillCleanseVocabulary.TryParse(null, out scope));
            Assert.Equal("all", SkillCleanseVocabulary.ToWire(SkillCleanseScope.All));
            Assert.Equal("vanilla", SkillCleanseVocabulary.ToWire(SkillCleanseScope.Vanilla));
            Assert.Equal("custom", SkillCleanseVocabulary.ToWire(SkillCleanseScope.Custom));
            Assert.True(SkillCleanseVocabulary.TryParse("control", out scope));
            Assert.Equal(SkillCleanseScope.Control, scope);
            Assert.True(SkillCleanseVocabulary.TryParse("dot", out scope));
            Assert.Equal(SkillCleanseScope.Dot, scope);
            Assert.Equal("control", SkillCleanseVocabulary.ToWire(SkillCleanseScope.Control));
            Assert.Equal("dot", SkillCleanseVocabulary.ToWire(SkillCleanseScope.Dot));
            Assert.Throws<ArgumentOutOfRangeException>(() => SkillCleanseVocabulary.ToWire((SkillCleanseScope)99));
        }

        [Fact]
        public void DebuffVocabulary_IsClosedSetOfEightKinds()
        {
            // M2（P0-4 破甲）：闭集 6 → 7，新词追加在末位（顺序即编辑器下拉顺序，改动需同步文档与 schema 包）。
            Assert.Equal(new[] { "slow", "attack_slow", "vuln", "stun", "taunt", "dot", "armor_break", "root" }, SkillDebuffVocabulary.Names);
            SkillDebuffKind kind;
            Assert.True(SkillDebuffVocabulary.TryParse("attack_slow", out kind));
            Assert.Equal(SkillDebuffKind.AttackSlow, kind);
            Assert.True(SkillDebuffVocabulary.TryParse("stun", out kind));
            Assert.Equal(SkillDebuffKind.Stun, kind);
            Assert.True(SkillDebuffVocabulary.TryParse("taunt", out kind));
            Assert.Equal(SkillDebuffKind.Taunt, kind);
            Assert.True(SkillDebuffVocabulary.TryParse("armor_break", out kind));
            Assert.Equal(SkillDebuffKind.ArmorBreak, kind);
            Assert.False(SkillDebuffVocabulary.TryParse("vulnerability", out kind));
            Assert.False(SkillDebuffVocabulary.TryParse("Slow", out kind));
            Assert.Equal("vuln", SkillDebuffVocabulary.ToWire(SkillDebuffKind.Vulnerable));
            Assert.Equal("dot", SkillDebuffVocabulary.ToWire(SkillDebuffKind.Dot));
            Assert.Equal("armor_break", SkillDebuffVocabulary.ToWire(SkillDebuffKind.ArmorBreak));
            Assert.Equal("root", SkillDebuffVocabulary.ToWire(SkillDebuffKind.Root));
        }

        [Fact]
        public void ResourceVocabulary_IsClosedSetOfThreeResources()
        {
            Assert.Equal(new[] { "hp", "spirit", "stamina" }, SkillResourceVocabulary.Names);
            SkillResourceKind resource;
            Assert.True(SkillResourceVocabulary.TryParse("spirit", out resource));
            Assert.Equal(SkillResourceKind.Spirit, resource);
            Assert.False(SkillResourceVocabulary.TryParse("mana", out resource));
            Assert.Equal("hp", SkillResourceVocabulary.ToWire(SkillResourceKind.Hp));
        }

        [Fact]
        public void DamageTypeVocabulary_IsClosedSetOfTenTypes()
        {
            Assert.Equal(
                new[] { "slash", "blunt", "pierce", "chop", "pickaxe", "spirit", "fire", "frost", "lightning", "poison" },
                SkillDamageTypeVocabulary.Names);
            SkillDamageType type;
            Assert.True(SkillDamageTypeVocabulary.TryParse("lightning", out type));
            Assert.Equal(SkillDamageType.Lightning, type);
            Assert.False(SkillDamageTypeVocabulary.TryParse("holy", out type));
            Assert.Equal("frost", SkillDamageTypeVocabulary.ToWire(SkillDamageType.Frost));
        }

        [Fact]
        public void BuffVocabulary_CoversEveryStatusStat()
        {
            // 增益词表必须对 StatusStat 全覆盖：任何一项都不能缺席，否则 apply_buff 写不出来
            foreach (StatusStat stat in Enum.GetValues(typeof(StatusStat)))
            {
                string wire = SkillBuffVocabulary.ToWire(stat);
                Assert.True(SkillParamSyntax.IsIdentifier(wire), "StatusStat." + stat + " 的线序列名不是小写标识符：" + wire);
                StatusStat parsed;
                Assert.True(SkillBuffVocabulary.TryParse(wire, out parsed), "线序列名无反向解析：" + wire);
                Assert.Equal(stat, parsed);
            }
            Assert.Equal(Enum.GetValues(typeof(StatusStat)).Length, SkillBuffVocabulary.Names.Count);
        }

        [Fact]
        public void BuffVocabulary_MapsToStatusStats()
        {
            StatusStat stat;
            Assert.True(SkillBuffVocabulary.TryParse("attack_speed_pct", out stat));
            Assert.Equal(StatusStat.AttackSpeedPct, stat);
            Assert.True(SkillBuffVocabulary.TryParse("shield_hp", out stat));
            Assert.Equal(StatusStat.ShieldHP, stat);
            Assert.False(SkillBuffVocabulary.TryParse("atk_speed", out stat));
        }

        [Fact]
        public void Vocabularies_AreAllLowercaseIdentifiers()
        {
            var groups = new[]
            {
                SkillCleanseVocabulary.Names, SkillDebuffVocabulary.Names,
                SkillResourceVocabulary.Names, SkillDamageTypeVocabulary.Names,
                SkillBuffVocabulary.Names, SkillV2Enums.ProjectilePatternNames
            };
            foreach (IReadOnlyList<string> names in groups)
            {
                Assert.NotEmpty(names);
                foreach (string name in names) Assert.True(SkillParamSyntax.IsIdentifier(name), "词表项不是小写标识符：" + name);
            }
        }

        [Fact]
        public void ProjectilePatternNames_AreExactlyTheFiveSpecPresets()
        {
            Assert.Equal(new[] { "linear", "spread", "pierce", "splash", "crescent" }, SkillV2Enums.ProjectilePatternNames);
            Assert.True(SkillV2Enums.IsProjectilePattern("crescent"));
            Assert.False(SkillV2Enums.IsProjectilePattern(""));
            Assert.False(SkillV2Enums.IsProjectilePattern(null));
        }
    }
}
