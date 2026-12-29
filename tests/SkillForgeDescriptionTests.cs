using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 05c1 片：自动描述生成器 xUnit 契约（伤害/增益/减益/投射物/引导各型 + 手改覆盖 + 改数跟随 + 组合/反应进描述）。
    /// 讲结果不讲实现：断言"火焰/潮湿减半"等结果措辞，不出现 apply/damage:scale= 等实现腔。
    /// </summary>
    public sealed class SkillForgeDescriptionTests
    {
        private static SkillDefV3 DamageDef()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1.5";
            def.Payloads[0].Params["type"] = "fire";
            return def;
        }

        // ============================================================================================
        // 各型生成
        // ============================================================================================

        [Fact]
        public void Generate_Damage_Fire_DescribesResultAndWetReaction()
        {
            string desc = SkillForgeDescription.Generate(DamageDef());
            Assert.Contains("1.5×", desc);
            Assert.Contains("火焰", desc);
            Assert.Contains("对潮湿目标减半", desc);
            Assert.DoesNotContain("apply", desc);
            Assert.DoesNotContain("scale=1.5", desc);
        }

        [Fact]
        public void Generate_Damage_Frost_OnePointFiveOnWet()
        {
            var def = DamageDef();
            def.Payloads[0].Params["type"] = "frost";
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("冰霜", desc);
            Assert.Contains("对潮湿目标 1.5 倍", desc);
        }

        [Fact]
        public void Generate_Damage_CompositeSecondaryFrost_AddsWetNote()
        {
            // R3a2：`secondary_type` 机制已删 ⇒ 副类型不再进描述（也就没有副类型的潮湿注记）
            var def = DamageDef(); // 主 fire
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("对潮湿目标减半", desc);   // 主 fire
        }

        [Fact]
        public void Generate_Empower_DescribesWindowAndCount()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            def.Delivery = SkillDelivery.Empower;
            def.Empower = new SkillDefEmpowerV3 { WindowTime = 6f, WindowCount = 3 };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1";

            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("赋能", desc);
            // 规格同步（2026-12-22 描述模板按 window_type 分支）：缺省 WindowType=Either 双值 ⇒ 新句式
            Assert.Contains("6 秒", desc);
            Assert.Contains("持续 6 秒或 3 次合格攻击（先到先结束）", desc);
        }

        [Fact]
        public void Generate_ReactiveWindow_DescribesWindow()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            def.Delivery = SkillDelivery.ReactiveWindow;
            def.DeliveryParams["window"] = "4";

            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("反击窗口", desc);
            Assert.Contains("4 秒", desc);
        }

        [Fact]
        public void Generate_Buff_MoveSpeedPct_DescribesStatAndPercent()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff });
            def.Payloads[0].Params["stat"] = "move_speed_pct";
            def.Payloads[0].Params["value"] = "20";
            def.Payloads[0].Params["duration"] = "5";

            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("移动速度", desc);
            Assert.Contains("+20%", desc);
            Assert.Contains("持续 5 秒", desc);
        }

        [Fact]
        public void Generate_Debuff_Slow_DescribesKindAndDuration()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff });
            def.Payloads[0].Params["stat"] = "slow";
            def.Payloads[0].Params["value"] = "50";
            def.Payloads[0].Params["duration"] = "3";

            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("减速", desc);
            Assert.Contains("持续 3 秒", desc);
        }

        [Fact]
        public void Generate_Dot_DescribesIntervalAndDuration()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Dot });
            def.Payloads[0].Params["type"] = "poison";
            def.Payloads[0].Params["scale"] = "0.8";
            def.Payloads[0].Params["interval"] = "2";
            def.Payloads[0].Params["duration"] = "6";

            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("毒素", desc);
            Assert.Contains("每 2 秒", desc);
            Assert.Contains("持续 6 秒", desc);
        }

        [Fact]
        public void Generate_Projectile_DescribesCountAndSpeed()
        {
            var def = DamageDef();
            def.Delivery = SkillDelivery.Projectile;
            def.DeliveryParams["speed"] = "10";
            def.DeliveryParams["count"] = "3";

            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("投射物", desc);
            Assert.Contains("3 发", desc);
            Assert.Contains("飞行速度 10", desc);
        }

        [Fact]
        public void Generate_Channel_DescribesDuration()
        {
            var def = DamageDef();
            def.Delivery = SkillDelivery.ChannelHold;
            def.Channel.Duration = 6f;

            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("引导 6 秒", desc);
        }

        [Fact]
        public void Generate_Heal_DescribesResource()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.HealResource });
            def.Payloads[0].Params["resource"] = "spirit";
            def.Payloads[0].Params["amount"] = "25";

            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("魂力", desc);
            Assert.Contains("25", desc);
        }

        [Fact]
        public void Generate_NullOrEmpty_ReturnsEmpty()
        {
            Assert.Equal("", SkillForgeDescription.Generate(null));
            Assert.Equal("", SkillForgeDescription.Generate(new SkillDefV3()));
        }

        // ============================================================================================
        // 手改覆盖 / 改数跟随
        // ============================================================================================

        [Fact]
        public void RefreshIfAuto_DescAutoTrue_WritesGeneratedDesc()
        {
            var def = DamageDef();
            def.DescAuto = true;
            Assert.True(SkillForgeDescription.RefreshIfAuto(def));
            Assert.Contains("火焰", def.DisplayDesc);
        }

        [Fact]
        public void RefreshIfAuto_DescAutoFalse_DoesNotOverrideManualDesc()
        {
            var def = DamageDef();
            def.DescAuto = false;
            def.DisplayDesc = "我手写的描述";
            Assert.False(SkillForgeDescription.RefreshIfAuto(def));
            Assert.Equal("我手写的描述", def.DisplayDesc);
        }

        [Fact]
        public void RefreshIfAuto_FollowsParamChange()
        {
            var def = DamageDef();
            def.DescAuto = true;
            SkillForgeDescription.RefreshIfAuto(def);
            Assert.Contains("1.5×", def.DisplayDesc);

            // 改数后描述跟随
            def.Payloads[0].Params["scale"] = "3";
            SkillForgeDescription.RefreshIfAuto(def);
            Assert.Contains("3×", def.DisplayDesc);
            Assert.DoesNotContain("1.5×", def.DisplayDesc);
        }

        [Fact]
        public void Resolve_DescAutoFalse_ReturnsManualDesc()
        {
            var def = DamageDef();
            def.DescAuto = false;
            def.DisplayDesc = "手改";
            Assert.Equal("手改", SkillForgeDescription.Resolve(def));
        }
    }
}
