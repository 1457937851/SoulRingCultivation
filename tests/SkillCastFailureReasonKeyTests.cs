using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// dd_cast reason 透传（2026-12 施工单）：锁定 <see cref="SkillCastFailureRules.ReasonKey"/> 契约。
    /// 背景：dd_cast 失败回显此前只读激活门 DenyReasonKey，激活门放行、CastSkill 仍拒时回退成模糊的
    /// "other"（把 C 片技能粒度施法门「有件但没拿在手上」误报成 other，诊断缺陷）。修复后 dd_cast 在
    /// 激活门放行但 CastSkill 拒放时透传真实失败原因。断言 t02 W01 cast denied reason holdweapon
    /// （bag/Club 两条）要求两条门回显同一 reason=skill_need_holdweapon。
    /// </summary>
    public sealed class SkillCastFailureReasonKeyTests
    {
        [Fact]
        public void ReasonKey_NeedHeldWeapon_MatchesActivationGateKey()
        {
            // C 片技能粒度施法门（NeedHeldWeapon）与激活门（SoulActivationRules.ReasonNeedHeldWeapon）
            // 说的是同一件事 ⇒ 复用同一本地化键，逐字一致（禁只改一边，否则 dd_cast 两条门回显分叉）。
            Assert.Equal(SoulActivationRules.ReasonNeedHeldWeapon,
                SkillCastFailureRules.ReasonKey(SkillCastFailure.NeedHeldWeapon));
            Assert.Equal("skill_need_holdweapon",
                SkillCastFailureRules.ReasonKey(SkillCastFailure.NeedHeldWeapon));
        }

        [Fact]
        public void ReasonKey_OtherReasons_ReturnEnumName()
        {
            // 其余枚举无本地化键，回显枚举名（稳定契约，不回退成 other）。
            Assert.Equal("NoSpirit", SkillCastFailureRules.ReasonKey(SkillCastFailure.NoSpirit));
            Assert.Equal("OnCooldown", SkillCastFailureRules.ReasonKey(SkillCastFailure.OnCooldown));
        }
    }
}
