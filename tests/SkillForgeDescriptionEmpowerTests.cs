using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 赋能描述模板按 `window_type` 分支（尘拍板）：
    /// 旧模板不看窗口类型，只要 WindowTime&gt;0 就拼「，持续 X 秒」、WindowCount&gt;0 就拼「或 N 次攻击」⇒
    /// 次数型写成「进入赋能状态或 4 次攻击」（语义不通）。新口径：
    ///   · time        → 「进入赋能状态，持续 X 秒」
    ///   · count       → 「进入赋能状态，接下来 N 次合格攻击有效」
    ///   · either 双值 → 「进入赋能状态，持续 X 秒或 N 次合格攻击（先到先结束）」
    ///   · either 单值 → 按那一边（同 time / count）
    /// 共用模板：工坊新建自动描述也走这条，改一处全部生效。
    /// </summary>
    public sealed class SkillForgeDescriptionEmpowerTests
    {
        private static SkillDefV3 EmpowerDef(SkillDefWindowType windowType, float time, int count)
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_EMPOWER_DESC",
                WuhunId = "W01",
                School = "强攻",
                Name = "赋能测试",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Empower,
                Cd = 8f,
                CostSpirit = 10f,
                DefVersion = 3,
                Payloads = new List<SkillDefPayloadV3>(),
                Empower = new SkillDefEmpowerV3
                {
                    WindowType = windowType,
                    WindowTime = time,
                    WindowCount = count,
                },
            };
        }

        [Fact]
        public void TimeType_SaysDurationOnly()
        {
            string desc = SkillForgeDescription.Generate(EmpowerDef(SkillDefWindowType.Time, 6f, 4));
            Assert.Contains("进入赋能状态，持续 6 秒", desc);
            Assert.DoesNotContain("接下来", desc);
            Assert.DoesNotContain("或 4 次攻击", desc);
            Assert.Contains("，期间每次合格攻击附带效果", desc);
        }

        [Fact]
        public void CountType_SaysNextNQualifiedAttacks()
        {
            string desc = SkillForgeDescription.Generate(EmpowerDef(SkillDefWindowType.Count, 0f, 4));
            Assert.Contains("进入赋能状态，接下来 4 次合格攻击有效", desc);
            Assert.DoesNotContain("持续", desc);
            Assert.DoesNotContain("进入赋能状态或", desc);
            Assert.Contains("，期间每次合格攻击附带效果", desc);
        }

        [Fact]
        public void EitherType_BothValues_SaysEitherWithFirstToEnd()
        {
            string desc = SkillForgeDescription.Generate(EmpowerDef(SkillDefWindowType.Either, 6f, 4));
            Assert.Contains("进入赋能状态，持续 6 秒或 4 次合格攻击（先到先结束）", desc);
            Assert.Contains("，期间每次合格攻击附带效果", desc);
        }

        [Fact]
        public void EitherType_OnlyTime_FallsBackToTimeWording()
        {
            string desc = SkillForgeDescription.Generate(EmpowerDef(SkillDefWindowType.Either, 6f, 0));
            Assert.Contains("进入赋能状态，持续 6 秒", desc);
            Assert.DoesNotContain("接下来", desc);
            Assert.DoesNotContain("先到先结束", desc);
        }

        [Fact]
        public void EitherType_OnlyCount_FallsBackToCountWording()
        {
            string desc = SkillForgeDescription.Generate(EmpowerDef(SkillDefWindowType.Either, 0f, 3));
            Assert.Contains("进入赋能状态，接下来 3 次合格攻击有效", desc);
            Assert.DoesNotContain("持续", desc);
            Assert.DoesNotContain("先到先结束", desc);
        }

        [Fact]
        public void CountType_IgnoresTimeField_TimeTypeIgnoresCountField()
        {
            // 求值单源 SkillEmpowerRules.Resolve：count 模式不看 T、time 模式不看 N（描述与运行期窗口口径一致）
            string countDesc = SkillForgeDescription.Generate(EmpowerDef(SkillDefWindowType.Count, 6f, 4));
            Assert.Contains("进入赋能状态，接下来 4 次合格攻击有效", countDesc);
            Assert.DoesNotContain("持续", countDesc);

            string timeDesc = SkillForgeDescription.Generate(EmpowerDef(SkillDefWindowType.Time, 5f, 9));
            Assert.Contains("进入赋能状态，持续 5 秒", timeDesc);
            Assert.DoesNotContain("接下来", timeDesc);
            Assert.DoesNotContain("先到先结束", timeDesc);
        }

        [Fact]
        public void WeaponGateSuffix_StaysIntactAfterWindowPhrase()
        {
            SkillDefV3 def = EmpowerDef(SkillDefWindowType.Count, 0f, 4);
            def.WeaponFilter = new SkillDefWeaponFilterV3
            {
                Filter = SkillDefWeaponFilter.Any,
                SkillTypes = "unarmed",
            };
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("进入赋能状态，接下来 4 次合格攻击有效，仅徒手或爪击命中时触发，期间每次合格攻击附带效果", desc);
        }
    }
}
