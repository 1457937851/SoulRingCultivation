using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 05b3：试跑路径（lint 红拦截 → 降型 → TryCompile）+ G42 多段连击结构 xUnit 契约。
    /// </summary>
    public sealed class SkillForgeTrialTests
    {
        private static SkillDefV3 ValidDef()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                // C 平衡批 C3：零代价压力红门（RZeroCostNoPressure）要求主动定义至少一项代价 ⇒ 探针统一给 CD 5
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f,
                SkillId = "CUST_TRIAL",
                WuhunId = "W01",
                School = "强攻",
                Name = "试跑技",
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = SkillDelivery.Instant,
                DmgScale = 1.5f,
            };
            def.TargetParams["radius"] = "5";
            SkillForgeEditing.AddPayload(def, SkillPayloadKind.Damage);
            def.Payloads[0].Params["scale"] = "1.2";
            return def;
        }

        // ============================================================================================
        // 试跑准备：lint 红拦截 / 降型编译
        // ============================================================================================

        [Fact]
        public void Prepare_ValidDef_OkWithPlanAndSummary()
        {
            var result = SkillForgeTrial.Prepare(ValidDef());
            Assert.True(result.Ok);
            Assert.NotNull(result.Plan);
            Assert.Equal("CUST_TRIAL", result.Plan.SkillId);
            Assert.Contains("瞄准=", result.Summary);
            Assert.Contains("投送=", result.Summary);
            Assert.Contains("效果块=1", result.Summary);
        }

        [Fact]
        public void Prepare_LintRed_BlocksAndGivesHumanSuggestion()
        {
            var def = ValidDef();
            def.FixedRing = 7; // 红：第 7 环保留真身
            var result = SkillForgeTrial.Prepare(def);
            Assert.False(result.Ok);
            Assert.Null(result.Plan);
            Assert.Contains("第 7 环", result.Error);
            Assert.Contains("必定技", result.Error);
        }

        [Fact]
        public void Prepare_CompileFail_ReturnsCompileError()
        {
            var def = ValidDef();
            def.Payloads.Clear(); // 空 payload → TryCompile 失败
            var result = SkillForgeTrial.Prepare(def);
            Assert.False(result.Ok);
            Assert.Contains("payloads", result.Error);
        }

        [Fact]
        public void Prepare_NullDef_ReturnsError()
        {
            var result = SkillForgeTrial.Prepare(null);
            Assert.False(result.Ok);
            Assert.NotNull(result.Error);
        }

        [Fact]
        public void Prepare_DowncastTryCompilePath_MatchesMigratorPath()
        {
            // 05b3 试跑路径 = SkillDefV3Downcast.TryCompile（与 04 迁移降型同骨干），
            // 证明编辑器试放不新造执行器。
            var def = ValidDef();
            SkillPrimitivePlan direct;
            string directErr;
            Assert.True(SkillDefV3Downcast.TryCompile(def, out direct, out directErr), directErr);

            var result = SkillForgeTrial.Prepare(def);
            Assert.True(result.Ok);
            Assert.Equal(direct.SkillId, result.Plan.SkillId);
            Assert.Equal(direct.Targeting.Kind, result.Plan.Targeting.Kind);
        }

        // ============================================================================================
        // G42 多段连击结构
        // ============================================================================================

        // ============================================================================================
        // 23 单：试放真机执行结果回显（DescribeExecute 纯函数）
        // ============================================================================================

        [Fact]
        public void DescribeExecute_OkWithTargets()
        {
            string msg = SkillForgeTrial.DescribeExecute(true, 3);
            Assert.StartsWith("✓ 已施放", msg);
            Assert.Contains("命中 3 目标", msg);
        }

        [Fact]
        public void DescribeExecute_OkWithTargets_ClarifiesHitScope()
        {
            // 27i refine：回显口径明示「命中 = 瞬间伤害 + DoT 施加」+ 异步投送后续命中另计
            string msg = SkillForgeTrial.DescribeExecute(true, 2);
            Assert.Contains("命中 2 目标（瞬间伤害+持续伤害；飞行/引导后续命中另计）", msg);
        }

        [Fact]
        public void DescribePreview_IncludesSummaryAndSafetyNote()
        {
            string msg = SkillForgeTrial.DescribePreview("瞄准=self 投送=instant 效果块=1");
            Assert.StartsWith("瞄准=self", msg);
            Assert.Contains(SkillForgeTrial.SafetyNote, msg);
            // 空摘要只出安全区提醒，不残留前导空格
            Assert.Equal("（" + SkillForgeTrial.SafetyNote + "）", SkillForgeTrial.DescribePreview(""));
        }

        [Fact]
        public void DescribeExecute_Failed_NoLocalPlayer_SingleSource()
        {
            string msg = SkillForgeTrial.DescribeExecute(false, 0, SkillForgeTrialExecuteFail.NoLocalPlayer);
            Assert.Contains("无本地玩家", msg);
        }

        [Fact]
        public void DescribeExecute_Failed_UnsupportedDelivery()
        {
            string msg = SkillForgeTrial.DescribeExecute(false, 0, SkillForgeTrialExecuteFail.UnsupportedDelivery);
            Assert.Contains("不支持", msg);
        }

        [Fact]
        public void DescribeExecute_Failed_ReturnsNotReady()
        {
            Assert.Contains("未就绪", SkillForgeTrial.DescribeExecute(false, 0));
        }

        // ============================================================================================
        // 27 隐藏闸：试放入口可见性（尘拍板 2026-11-29 暂时隐藏——玩家只允许做完技能获取后释放）
        // ============================================================================================

        [Fact]
        public void EntryVisible_CfgMissing_FailClosed()
        {
            Assert.False(SkillForgeTrial.IsEntryVisible(null));
        }

        [Fact]
        public void EntryVisible_PlayerDefaultOff_Hidden()
        {
            Assert.False(SkillForgeTrial.IsEntryVisible(false));
        }

        [Fact]
        public void EntryVisible_DevSwitchOn_Visible()
        {
            Assert.True(SkillForgeTrial.IsEntryVisible(true));
        }
    }
}
