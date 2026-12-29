using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// A4（2026-12-16）：触发方式切换（trigger.kind meta 下拉 → TryWriteTriggerKind）后参数字典重建锁。
    /// Core 纯函数直测：切触发方式 ⇒ 走与投送/瞄准主枚举同一套 RebuildParamDictFor 口径，
    /// 残留的 duration/lock_move/interval 等旧形态键被清；受击触发的修饰键组（reactive_window=1 +
    /// hit_timing/window/charges）作为刚写入的合法负载被保留；结果一律过语法层 TryValidateDeliveryParams。
    /// </summary>
    public sealed class TriggerKindRebuildParamDictA4Tests
    {
        private static SkillDefV3 Active(SkillDelivery delivery, Dictionary<string, string> p)
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                Delivery = delivery,
                DeliveryParams = p ?? new Dictionary<string, string>(StringComparer.Ordinal)
            };
        }

        private static Dictionary<string, string> Params(params string[] kv)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i + 1 < kv.Length; i += 2) d[kv[i]] = kv[i + 1];
            return d;
        }

        private static void AssertDeliveryValid(SkillDefV3 def)
        {
            string error;
            Assert.True(SkillParamRules.TryValidateDeliveryParams(def.Delivery,
                SkillParamMap.FromDictionary(def.DeliveryParams, ""), out error), error);
        }

        [Fact]
        public void ChannelHoldToInstant_ClearsDurationAndChannelKeys()
        {
            var def = Active(SkillDelivery.ChannelHold, Params("duration", "6", "lock_move", "1", "interval", "0.5"));
            Assert.True(ForgePanelLayerMap.TryWriteTriggerKind(def, "instant"));
            Assert.Equal(SkillDelivery.Instant, def.Delivery);
            Assert.False(def.DeliveryParams.ContainsKey("duration"));
            Assert.False(def.DeliveryParams.ContainsKey("lock_move"));
            Assert.False(def.DeliveryParams.ContainsKey("interval"));
            Assert.Empty(def.DeliveryParams);
            AssertDeliveryValid(def);
        }

        [Fact]
        public void MetaTriggerWrite_ToInstant_ClearsStaleDuration()
        {
            // 面板 meta 写侧路径（TryWrite → DerivedTriggerKind → TryWriteTriggerKind）同样清残留。
            var def = Active(SkillDelivery.ChannelHold, Params("duration", "6", "lock_move", "1"));
            Assert.True(ForgePanelLayerMap.TryWrite(def, "trigger", "kind", "instant"));
            Assert.Equal(SkillDelivery.Instant, def.Delivery);
            Assert.False(def.DeliveryParams.ContainsKey("duration"));
            AssertDeliveryValid(def);
        }

        [Fact]
        public void ToEmpower_ClearsAllDeliveryParams()
        {
            var def = Active(SkillDelivery.Instant, Params("duration", "6", "lock_move", "1"));
            Assert.True(ForgePanelLayerMap.TryWriteTriggerKind(def, "empower"));
            Assert.Equal(SkillDelivery.Empower, def.Delivery);
            Assert.Empty(def.DeliveryParams);
            AssertDeliveryValid(def);
        }

        [Fact]
        public void ToChannelHold_SeedsRequiredKeys_SoSyntaxAccepts()
        {
            var def = Active(SkillDelivery.Instant, Params("duration", "6"));
            Assert.True(ForgePanelLayerMap.TryWriteTriggerKind(def, "channel_hold"));
            Assert.Equal(SkillDelivery.ChannelHold, def.Delivery);
            Assert.True(def.DeliveryParams.ContainsKey("duration"));
            Assert.Equal("1", def.DeliveryParams["lock_move"]);
            Assert.Equal("6", def.DeliveryParams["duration"]);   // 已有值不被覆盖
            AssertDeliveryValid(def);
        }

        [Fact]
        public void ProjectileChannelToInstant_ClearsDuration_KeepsCarrierParams()
        {
            var def = Active(SkillDelivery.Projectile,
                Params("speed", "24", "channel_hold", "1", "duration", "6", "hit_timing", "on_block"));
            Assert.True(ForgePanelLayerMap.TryWriteTriggerKind(def, "instant"));
            Assert.Equal(SkillDelivery.Projectile, def.Delivery);
            Assert.False(def.DeliveryParams.ContainsKey("channel_hold"));
            Assert.False(def.DeliveryParams.ContainsKey("duration"));
            Assert.False(def.DeliveryParams.ContainsKey("hit_timing"));
            Assert.Equal("24", def.DeliveryParams["speed"]);
            AssertDeliveryValid(def);
        }

        [Fact]
        public void ReactiveWindow_PreservesModifiers_ClearsStaleChannelKeys()
        {
            var def = Active(SkillDelivery.Instant, Params("duration", "6", "lock_move", "1"));
            Assert.True(ForgePanelLayerMap.TryWriteTriggerKind(def, "reactive_window"));
            Assert.Equal(SkillDelivery.Instant, def.Delivery);
            Assert.Equal("1", def.DeliveryParams[SkillReactiveRules.ReactiveWindowParamKey]);
            Assert.Equal(ForgeModelDefaults.TriggerHitTiming, def.DeliveryParams[SkillReactiveRules.HitTimingParamKey]);
            Assert.Equal("5", def.DeliveryParams["window"]);
            Assert.Equal("1", def.DeliveryParams["charges"]);
            Assert.False(def.DeliveryParams.ContainsKey("duration"));
            Assert.False(def.DeliveryParams.ContainsKey("lock_move"));
            AssertDeliveryValid(def);
        }

        [Fact]
        public void ReactiveWindowProjectile_ThenChannelHold_ReplacesReactiveModifiers()
        {
            var def = Active(SkillDelivery.Projectile, Params("speed", "24"));
            Assert.True(ForgePanelLayerMap.TryWriteTriggerKind(def, "reactive_window"));
            Assert.Equal(SkillDelivery.Projectile, def.Delivery);
            Assert.Equal("1", def.DeliveryParams[SkillReactiveRules.ReactiveWindowParamKey]);
            AssertDeliveryValid(def);

            Assert.True(ForgePanelLayerMap.TryWriteTriggerKind(def, "channel_hold"));
            Assert.Equal(SkillDelivery.Projectile, def.Delivery);
            Assert.Equal("1", def.DeliveryParams[SkillChannelCarrierRules.ChannelHoldParamKey]);
            Assert.True(def.DeliveryParams.ContainsKey("duration"));
            Assert.False(def.DeliveryParams.ContainsKey(SkillReactiveRules.ReactiveWindowParamKey));
            Assert.False(def.DeliveryParams.ContainsKey(SkillReactiveRules.HitTimingParamKey));
            Assert.False(def.DeliveryParams.ContainsKey("window"));
            // 通道 duration 仍按既有缺省落种（ForgeModelDefaults.TriggerDuration = 0，面板由「缺：duration」提示引导填写）
            def.DeliveryParams["duration"] = "6";
            AssertDeliveryValid(def);
        }

        [Fact]
        public void ReactiveWindowToInstant_ClearsModifiers()
        {
            var def = Active(SkillDelivery.Instant, Params("duration", "6"));
            Assert.True(ForgePanelLayerMap.TryWriteTriggerKind(def, "reactive_window"));
            Assert.True(ForgePanelLayerMap.TryWriteTriggerKind(def, "instant"));
            Assert.Equal(SkillDelivery.Instant, def.Delivery);
            Assert.Empty(def.DeliveryParams);
            AssertDeliveryValid(def);
        }
    }
}
