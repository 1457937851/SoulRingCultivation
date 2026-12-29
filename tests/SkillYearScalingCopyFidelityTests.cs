using System;
using System.Collections.Generic;
using System.Reflection;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// F5 收口（12 单 e 片 flash 闸门）：`SkillPrimitivePlan.RescaledForYear` 私有复制构造的**反射防漂移锁**——
    /// 枚举 SkillPrimitivePlan / TargetingPlan / DeliveryPlan / PayloadPlan 的全部 public instance 字段，
    /// 断言「除 4 组缩放参数（范围/时长/CD/层数）外与源 plan 逐字段相等」；TargetingOptions 字段必须已摊平到
    /// TargetingPlan 且重建后原值保留。未来给任一结构加字段而复制构造漏拷 ⇒ 新计划里是默认值 ⇒ 本锁必红。
    /// 曲线全部用精确倍数（linear ×2/×3，x=10）保证浮点逐位可比。
    /// </summary>
    public sealed class SkillYearScalingCopyFidelityTests
    {

        // ============================================================================================
        // 反射逐字段断言（缩放集 = 4 组参数；其余逐字段相等）
        // ============================================================================================

        private static void AssertTargetingFields(TargetingPlan src, TargetingPlan act)
        {
            Assert.NotSame(src, act);
            foreach (FieldInfo f in PublicInstanceFields(typeof(TargetingPlan)))
            {
                object s = f.GetValue(src);
                object a = f.GetValue(act);
                switch (f.Name)
                {
                    case "Radius":
                    case "Range":
                    case "Length":
                    case "Width":
                        Assert.Equal((float)s * 2f, (float)a);   // 范围曲线 ×2
                        break;
                    default:
                        Assert.Equal(s, a);   // Angle/MaxTargets/Offset/选项全字段…：漏拷必红
                        break;
                }
            }
        }

        private static void AssertDeliveryFields(DeliveryPlan src, DeliveryPlan act)
        {
            Assert.NotSame(src, act);
            foreach (FieldInfo f in PublicInstanceFields(typeof(DeliveryPlan)))
            {
                object s = f.GetValue(src);
                object a = f.GetValue(act);
                switch (f.Name)
                {
                    case "Duration":
                    case "ChannelDuration":
                        Assert.Equal((float)s * 3f, (float)a);   // 时长曲线 ×3（别名随构造器重推）
                        break;
                    case "Distance":
                    case "DashDistance":
                    case "Radius":
                    case "SplashRadius":
                        Assert.Equal((float)s * 2f, (float)a);   // 范围曲线 ×2
                        break;
                    default:
                        Assert.Equal(s, a);   // Count/Interval/Speed/TickInterval/SpreadDeg/标志位…：漏拷必红
                        break;
                }
            }
        }

        private static void AssertPayloadFields(PayloadPlan src, PayloadPlan act)
        {
            Assert.NotSame(src, act);
            foreach (FieldInfo f in PublicInstanceFields(typeof(PayloadPlan)))
            {
                object s = f.GetValue(src);
                object a = f.GetValue(act);
                switch (f.Name)
                {
                    case "Duration":
                        Assert.Equal((float)s * 3f, (float)a);   // 时长曲线 ×3
                        break;
                    case "Radius":
                        Assert.Equal((float)s * 2f, (float)a);   // 范围曲线 ×2
                        break;
                    case "MaxStacks":
                        Assert.Equal((int)s * 2, (int)a);        // 层数曲线 ×2（3 → 6）
                        break;
                    default:
                        Assert.Equal(s, a);   // Scale/Amount/Value/Cooldown/Count/词表/原文字典…：漏拷必红
                        break;
                }
            }
        }

        // ============================================================================================
        // 构造辅助
        // ============================================================================================

        private static FieldInfo[] PublicInstanceFields(Type t)
        {
            return t.GetFields(BindingFlags.Public | BindingFlags.Instance);
        }

        private static SkillPrimitivePlan Compile(SkillDefV3 def)
        {
            Assert.True(SkillDefV3Migrator.TryCompile(def, out SkillPrimitivePlan plan, out string error), error);
            return plan;
        }
    }
}
