using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M4 工单 03（武魂真身动画驱动）核心纯逻辑测试：BeastAnimRules。
    public sealed class M4BeastAnimRulesTests
    {
        // ---------- LocomotionGain ----------

        [Theory]
        [InlineData(5f, 10f, 0.5f)]
        [InlineData(10f, 5f, 2.0f)]
        [InlineData(6f, 6f, 1.0f)]
        [InlineData(7.5f, 3f, 2.5f)]
        public void LocomotionGain_NormalRatio(float player, float prefab, float expected)
        {
            Assert.Equal(expected, BeastAnimRules.LocomotionGain(player, prefab), 6);
        }

        [Fact]
        public void LocomotionGain_ClampsToLowerBound()
        {
            Assert.Equal(0.5f, BeastAnimRules.LocomotionGain(1f, 100f), 6);
        }

        [Fact]
        public void LocomotionGain_ClampsToUpperBound()
        {
            Assert.Equal(3.0f, BeastAnimRules.LocomotionGain(100f, 1f), 6);
        }

        [Theory]
        [InlineData(float.NaN, 5f)]
        [InlineData(5f, float.NaN)]
        [InlineData(float.PositiveInfinity, 5f)]
        [InlineData(5f, float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity, 5f)]
        [InlineData(5f, float.NegativeInfinity)]
        [InlineData(0f, 5f)]
        [InlineData(-3f, 5f)]
        [InlineData(5f, 0f)]
        [InlineData(5f, -3f)]
        [InlineData(5f, 0.005f)]
        public void LocomotionGain_InvalidInputsFallbackToOne(float player, float prefab)
        {
            Assert.Equal(1f, BeastAnimRules.LocomotionGain(player, prefab), 6);
        }

        // ---------- ShouldFireAttack（上升沿四组合状态表） ----------

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(false, true, true)]
        [InlineData(true, false, false)]
        [InlineData(true, true, false)]
        public void ShouldFireAttack_RisingEdgeOnly(bool was, bool isNow, bool expected)
        {
            Assert.Equal(expected, BeastAnimRules.ShouldFireAttack(was, isNow));
        }

        // ---------- BuildAttackTriggerCandidates ----------

        [Fact]
        public void BuildAttackTriggerCandidates_NoSuffixes_BasesOnly()
        {
            var got = BeastAnimRules.BuildAttackTriggerCandidates("attack", 0, 0);
            Assert.Equal(new[] { "attack", "attack0", "attack1" }, got);
        }

        [Fact]
        public void BuildAttackTriggerCandidates_ChainLevels()
        {
            var got = BeastAnimRules.BuildAttackTriggerCandidates("attack", 3, 0);
            Assert.Equal(new[] { "attack0", "attack1", "attack2", "attack" }, got);
        }

        [Fact]
        public void BuildAttackTriggerCandidates_RandomVariants()
        {
            var got = BeastAnimRules.BuildAttackTriggerCandidates("bite", 0, 2);
            Assert.Equal(new[] { "bite0", "bite1", "bite", "attack", "attack0", "attack1" }, got);
        }

        [Fact]
        public void BuildAttackTriggerCandidates_ChainAndRandom_DedupKeepsOrder()
        {
            var got = BeastAnimRules.BuildAttackTriggerCandidates("slash", 2, 2);
            Assert.Equal(new[] { "slash0", "slash1", "slash", "attack", "attack0", "attack1" }, got);
        }

        [Fact]
        public void BuildAttackTriggerCandidates_EmptyInput_FallbacksOnly()
        {
            var got = BeastAnimRules.BuildAttackTriggerCandidates("", 0, 0);
            Assert.Equal(new[] { "attack", "attack0", "attack1" }, got);

            var gotNull = BeastAnimRules.BuildAttackTriggerCandidates(null, 2, 2);
            Assert.Equal(new[] { "attack", "attack0", "attack1" }, gotNull);
        }

        [Fact]
        public void BuildAttackTriggerCandidates_ChainLevelsCapped()
        {
            // 防御封顶：chainLevels=999 被钳制到 16（a0..a15）+ 基础名 a + 兜底 3 个 = 20，绝不按 999 铺开。
            var got = BeastAnimRules.BuildAttackTriggerCandidates("a", 999, 0);
            Assert.Equal(20, got.Length);
            Assert.Contains("a15", got);
            Assert.DoesNotContain("a16", got);
            Assert.Equal("attack1", got[got.Length - 1]); // 兜底保序收尾
        }

        // ---------- MergeTriggerCandidates（切片 2：攻击触发器兑底合并） ----------

        [Fact]
        public void MergeTriggerCandidates_DragonExplicitMisses_FallsBackToAttackPrefixes()
        {
            // Dragon 武器配置候选 ["bite","attack","attack0","attack1"] 在真实 Trigger 集中全部落空，
            // 兑底应命中以 attack 开头的 attack_bite / attack_claw_left，并过滤 jump / stagger。
            var explicitCandidates = BeastAnimRules.BuildAttackTriggerCandidates("bite", 0, 0);
            var triggers = new[] { "attack_bite", "attack_claw_left", "jump", "stagger" };
            var got = BeastAnimRules.MergeTriggerCandidates(explicitCandidates, triggers);
            Assert.Equal(new[] { "attack_bite", "attack_claw_left" }, got);
        }

        [Fact]
        public void MergeTriggerCandidates_TrollKeepsExplicitHitThenAppendsMeleeWords()
        {
            var triggers = new[] { "attack", "punch", "swing_logv", "jump" };
            var got = BeastAnimRules.MergeTriggerCandidates(new[] { "attack", "attack0", "attack1" }, triggers);
            Assert.Equal(new[] { "attack", "punch", "swing_logv" }, got);
        }

        [Fact]
        public void MergeTriggerCandidates_ExcludesTauntAndNonAttackTriggers()
        {
            // Spec 审察打回强化：explicitCandidates 直接含 attack_taunt 时，第 1 阶段也必须剔除它；
            // 其余合法攻击候选（attack_bite / attack_claw_left）保序保留，兜底阶段不得把 attack_taunt 再捞回来。
            // 覆盖 Dragon 参数表：attack_bite/attack_claw_left/attack_claw_right/attack_iceball/attack_breath。
            var triggers = new[] { "attack_taunt", "attack_bite", "attack_claw_left", "attack_claw_right", "attack_iceball", "attack_breath", "jump", "stagger" };
            var got = BeastAnimRules.MergeTriggerCandidates(new[] { "attack_taunt", "attack_bite", "attack_claw_left" }, triggers);
            Assert.DoesNotContain("attack_taunt", got);
            Assert.DoesNotContain("taunt", got);
            Assert.Equal("attack_bite", got[0]); // 首位为合法攻击候选，嘲讽被剔除后不占位
            Assert.Equal(new[] { "attack_bite", "attack_claw_left", "attack_claw_right", "attack_iceball", "attack_breath" }, got);
        }

        [Fact]
        public void MergeTriggerCandidates_ExcludesTauntInFallbackPhase()
        {
            // 兑底阶段（explicit 全部落空）同样不得把 attack_taunt 当攻击 trigger 捞出来。
            var triggers = new[] { "attack_taunt", "attack_bite", "jump", "stagger", "attack_claw_right" };
            var got = BeastAnimRules.MergeTriggerCandidates(new[] { "attack" }, triggers);
            Assert.Equal(new[] { "attack_bite", "attack_claw_right" }, got);
        }

        [Fact]
        public void MergeTriggerCandidates_DedupKeepsOrder()
        {
            var triggers = new[] { "attack_bite", "attack" };
            var got = BeastAnimRules.MergeTriggerCandidates(new[] { "attack_bite", "attack_bite" }, triggers);
            Assert.Equal(new[] { "attack_bite", "attack" }, got);
        }

        [Fact]
        public void MergeTriggerCandidates_NullOrEmptyInputsYieldEmpty()
        {
            Assert.Empty(BeastAnimRules.MergeTriggerCandidates(null, null));
            Assert.Empty(BeastAnimRules.MergeTriggerCandidates(new string[0], new string[0]));
            Assert.Empty(BeastAnimRules.MergeTriggerCandidates(new[] { "attack" }, new string[0]));
            Assert.Empty(BeastAnimRules.MergeTriggerCandidates(null, new[] { "jump" }));
        }

        [Theory]
        [InlineData("attack", true)]
        [InlineData("attack_bite", true)]
        [InlineData("attack_claw_left", true)]
        [InlineData("attack_taunt", false)]
        [InlineData("punch", true)]
        [InlineData("swing_logv", true)]
        [InlineData("swing_logh", true)]
        [InlineData("throw", true)]
        [InlineData("jump", false)]
        [InlineData("stagger", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsMeleeAttackTriggerName_Classifies(string name, bool expected)
        {
            Assert.Equal(expected, BeastAnimRules.IsMeleeAttackTriggerName(name));
        }

        // ---------- M7-08：表现语义 trigger 判定 + 三分类（pose 目录扩充单真源） ----------

        [Theory]
        [InlineData("roar", true)]
        [InlineData("howl", true)]
        [InlineData("jump", true)]
        [InlineData("emote_roar", true)]
        [InlineData("wakeup", true)]
        [InlineData("stagger", true)]
        [InlineData("taunt", true)]
        [InlineData("growl", true)]
        [InlineData("attack", false)]
        [InlineData("attack_bite", false)]
        [InlineData("punch", false)]
        [InlineData("walk", false)]
        [InlineData("idle", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsExpressionTriggerName_Classifies(string name, bool expected)
        {
            Assert.Equal(expected, BeastAnimRules.IsExpressionTriggerName(name));
        }

        [Theory]
        [InlineData("attack", BeastAnimRules.TriggerKind.Attack)]
        [InlineData("attack1", BeastAnimRules.TriggerKind.Attack)]
        [InlineData("attack_bite", BeastAnimRules.TriggerKind.Attack)]
        [InlineData("punch", BeastAnimRules.TriggerKind.Attack)]
        [InlineData("swing_logv", BeastAnimRules.TriggerKind.Attack)]
        [InlineData("throw", BeastAnimRules.TriggerKind.Attack)]
        [InlineData("attack_roar", BeastAnimRules.TriggerKind.Attack)]  // Attack 优先于 Expression
        [InlineData("roar", BeastAnimRules.TriggerKind.Expression)]
        [InlineData("howl", BeastAnimRules.TriggerKind.Expression)]
        [InlineData("jump", BeastAnimRules.TriggerKind.Expression)]
        [InlineData("wakeup", BeastAnimRules.TriggerKind.Expression)]
        [InlineData("stagger", BeastAnimRules.TriggerKind.Expression)]
        [InlineData("taunt", BeastAnimRules.TriggerKind.Expression)]
        [InlineData("attack_taunt", BeastAnimRules.TriggerKind.Expression)]  // 嘲讽不是攻击，归表现
        [InlineData("walk", BeastAnimRules.TriggerKind.None)]
        [InlineData("idle", BeastAnimRules.TriggerKind.None)]
        [InlineData("death", BeastAnimRules.TriggerKind.None)]
        [InlineData("", BeastAnimRules.TriggerKind.None)]
        [InlineData(null, BeastAnimRules.TriggerKind.None)]
        public void ClassifyTriggerKind_Classifies(string name, BeastAnimRules.TriggerKind expected)
        {
            Assert.Equal(expected, BeastAnimRules.ClassifyTriggerKind(name));
        }

        // ---------- SanitizeFinite ----------

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void SanitizeFinite_NonFiniteFallsBack(float v)
        {
            Assert.Equal(7.5f, BeastAnimRules.SanitizeFinite(v, 7.5f), 6);
        }

        [Fact]
        public void SanitizeFinite_FinitePassesThrough()
        {
            Assert.Equal(3.25f, BeastAnimRules.SanitizeFinite(3.25f, 1f), 6);
            Assert.Equal(0f, BeastAnimRules.SanitizeFinite(0f, 1f), 6);
            Assert.Equal(-2f, BeastAnimRules.SanitizeFinite(-2f, 1f), 6);
        }

        // ---------- MatchesAttackTag（还原 Player.InAttack 过渡期语义） ----------

        [Fact]
        public void MatchesAttackTag_NotInTransition_UsesCurrentTag()
        {
            Assert.True(BeastAnimRules.MatchesAttackTag(100, 200, false, 100));
            Assert.False(BeastAnimRules.MatchesAttackTag(100, 200, false, 200));
        }

        [Fact]
        public void MatchesAttackTag_InTransition_PrefersNextTag()
        {
            Assert.True(BeastAnimRules.MatchesAttackTag(100, 200, true, 200));
            Assert.False(BeastAnimRules.MatchesAttackTag(100, 200, true, 100));
        }

        // ---------- M8 飞行动画片：flying 专用通道单源 + 宿主调用点源码锁 ----------

        [Fact]
        public void LocomotionBools_ExcludesFlying_KeepsFourSharedBools()
        {
            // 镜像路径要求「克隆体有 ∧ 源玩家有」同名参数，而原版玩家控制器没有 flying
            // （基线 dev/baselines/anim_triggers_baseline.json：150 个参数无 flying）⇒ 白名单里留着它只会制造
            // 「两处各写」（镜像恒不写、直写通道各写一次）。故必须摘出，且任何大小写变体也不许回来。
            foreach (string name in BeastAnimRules.LocomotionBools)
            {
                Assert.NotEqual("flying", name, StringComparer.OrdinalIgnoreCase);
            }

            // 其余共有 bool 原样保留（防有人为了摘 flying 把整张表清空/改序）
            Assert.Equal(new[] { "onGround", "inWater", "encumbered", "blocking" }, BeastAnimRules.LocomotionBools);

            // flying 只许存在于直写通道常量里，不许与镜像白名单重名
            Assert.DoesNotContain(BeastAnimRules.FlyingParamName, BeastAnimRules.LocomotionBools);
        }

        [Fact]
        public void FlyParamNames_ExactValues_NonEmptyAndDistinct()
        {
            Assert.Equal("flying", BeastAnimRules.FlyingParamName);
            Assert.Equal("fly_takeoff", BeastAnimRules.FlyTakeoffTriggerName);
            Assert.Equal("fly_land", BeastAnimRules.FlyLandTriggerName);

            Assert.False(string.IsNullOrWhiteSpace(BeastAnimRules.FlyingParamName));
            Assert.False(string.IsNullOrWhiteSpace(BeastAnimRules.FlyTakeoffTriggerName));
            Assert.False(string.IsNullOrWhiteSpace(BeastAnimRules.FlyLandTriggerName));

            var set = new HashSet<string>(StringComparer.Ordinal)
            {
                BeastAnimRules.FlyingParamName,
                BeastAnimRules.FlyTakeoffTriggerName,
                BeastAnimRules.FlyLandTriggerName,
            };
            Assert.Equal(3, set.Count);
        }

        [Fact]
        public void HostUpdate_WritesCloneFlyingBoolAndEdgeTriggers()
        {
            // 宿主 src/BeastTrueFormAnim.cs 不在测试编译单元内（tests 只引用 Core），所以行为只能靠方法体切片源码锁
            // 钉住调用点——先剔注释再匹配（否则注释里的同名字样会假绿），并锚定到 Update 方法体。
            string body = StripComments(ExtractMethodBody(HostSource(), "private void Update()"));

            // 直写通道：源玩家 m_flying（public 字段）→ 克隆体 flying，且只在有该参数时写
            Assert.Contains("if (_hasFlying)", body);
            Assert.Contains("bool srcFlying = Source.m_flying;", body);
            Assert.Contains("_anim.SetBool(_flyingHash, srcFlying);", body);
            Assert.Equal(1, CountOf(body, "SetBool(_flyingHash"));

            // 镜像循环保持原样：bool 仍只从 _boolHashes 来（flying 不进镜像集合，防两处各写）
            Assert.Contains("_anim.SetBool(h, _srcAnim.GetBool(h));", body);

            // 边沿 trigger 必须落在 `srcFlying != _wasFlying` 的块内（带前后文锚点，不是全文命中）
            string edge = ExtractMethodBody(body, "if (srcFlying != _wasFlying)");
            Assert.Contains("if (_hasTakeoff) _anim.SetTrigger(_takeoffHash);", edge);
            Assert.Contains("_anim.SetTrigger(_landHash);", edge);
            Assert.Contains("_wasFlying = srcFlying;", edge);
        }

        [Fact]
        public void HostStart_DiscoversFlyParamsWithTypeGuardAndLeavesTrace()
        {
            string body = StripComments(ExtractMethodBody(HostSource(), "private void Start()"));

            // flying 必须是 Bool 才入库
            Assert.Contains("AnimatorControllerParameterType.Bool", body);
            // 两个 trigger 各自先验类型（缺参数/类型不符一律视为无）
            Assert.Contains("if (IsTriggerParam(takeoffHash))", body);
            Assert.Contains("if (IsTriggerParam(landHash))", body);
            // 边沿基准起手 = 当前源值（玩家已在飞时创建克隆体，不补打起飞 trigger）
            Assert.Contains("_wasFlying = Source != null && Source.m_flying;", body);
            // 留痕：发现结果必须进 attached 日志（解析≠消费，不许静默跳过）
            Assert.Contains("\" flyParam=\"", body);
            Assert.Contains("\" flyTrig=\"", body);
        }

        [Fact]
        public void HostIsTriggerParam_RequiresTriggerType()
        {
            string body = StripComments(ExtractMethodBody(HostSource(), "private bool IsTriggerParam(int hash)"));
            Assert.Contains("AnimatorControllerParameterType.Trigger", body);
            Assert.Contains("out type", body);
        }

        [Fact]
        public void HostProbe_ReportsFlyingAndCurrentState()
        {
            string body = StripComments(ExtractMethodBody(HostSource(), "public string GetSummaryLine()"));
            Assert.Contains("\" flyParam=\"", body);
            Assert.Contains("\" flying=\"", body);
            Assert.Contains("_anim.GetBool(_flyingHash)", body);
            Assert.Contains("\" state=\"", body);
        }

        // ---------- helpers ----------

        /// <summary>宿主驱动源码（src/BeastTrueFormAnim.cs，UTF-8 无 BOM 读，保 CJK 注释不误判）。</summary>
        private static string HostSource()
        {
            string path = Path.Combine(RepoRoot(), "src", "BeastTrueFormAnim.cs");
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）。旧拷贝不识别 char 字面量，会错进字符串状态并漏剥后续注释；本文件实际输入逐字节不变。</summary>
        private static string StripComments(string src)
        {
            return SourceLockKit.StripComments(src);
        }

        /// <summary>取 anchor 之后第一对花括号的内容（含花括号）——用于把断言锚定到具体方法体/语句块。</summary>
        private static string ExtractMethodBody(string src, string anchor)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(src, anchor);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
