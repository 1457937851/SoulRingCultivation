using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-R1b（retro 审计 C12/C13/C14）：payload **per-kind 白名单与执行端消费一致性**。
    ///
    /// 三连的共同病灶是「白名单放行 ≠ 执行端真的消费」：
    ///  C12 `apply_buff` / `cleanse` 执行端按 `p.Radius` 选友方，per-kind 却拒写 radius
    ///      → 群体增益/群体驱散被自己封死（能力写了就报红，等于不存在）。修法：补放行。
    ///  C13 `dot` per-kind 放行 stagger/knockback，但 `DealDotTick` 逐跳只 `WriteDamage`，
    ///      两个键写了保存/编译全过、运行时静默无效。修法：收回放行（写了就报红）。
    ///  C14 `ally_damage_share` per-kind 只放 `ratio/radius`，`AllyDamageShareRuntime` 的
    ///      「delivery.Duration 优先 → payload.Duration 兜底」第二段恒不可达（死分支）。修法：补放行 duration。
    ///
    /// 缺省=旧行为：基线 data/active_skill_defs.csv 的 45 处 `dot:` 块只带 scale/duration/interval/type，
    /// 无任何 stagger/knockback → 收回放行对既有数据零影响（另见
    /// BuffSemanticsChainTests.Baseline_AllRows_StillCompile_AndNoSemanticKeysPresent 的全量编译基线）。
    /// </summary>
    public sealed class SkillPayloadPerKindIdentityTests
    {
        private const string ActiveFile = "active_skill_defs.csv";

        // ============================================================================================
        // C12：apply_buff / cleanse 放行 radius（执行端真按 p.Radius 选友方）
        // ============================================================================================

        [Fact]
        public void C12_ApplyBuff_Radius_AllowedByPerKindWhitelist()
        {
            // 修前：payload=apply_buff 不接受参数 'radius'（群体增益封死）
            List<SkillPayloadSpec> payloads;
            string error;
            Assert.True(SkillParamSyntax.TryParsePayloadList(
                "apply_buff:stat=shield_hp,value=40,duration=6,radius=8", out payloads, out error), error);
            Assert.True(SkillParamRules.TryValidatePayload(payloads[0], out error), error);
        }

        [Fact]
        public void C12_Cleanse_Radius_AllowedByPerKindWhitelist()
        {
            // 修前：payload=cleanse 不接受参数 'radius'（群体驱散封死）
            List<SkillPayloadSpec> payloads;
            string error;
            Assert.True(SkillParamSyntax.TryParsePayloadList(
                "cleanse:count=2,type=custom,radius=8", out payloads, out error), error);
            Assert.True(SkillParamRules.TryValidatePayload(payloads[0], out error), error);
        }

        [Fact]
        public void C12_Radius_LandsInPlan_ForBothKinds()
        {
            // 白名单放行只是第一环：radius 必须真的落进 PayloadPlan.Radius（否则又是「解析≠消费」）
            SkillPrimitivePlan buffPlan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(
                Row(SkillTargeting.AlliesRadius, "radius=8", SkillDelivery.Instant, "",
                    "apply_buff:stat=shield_hp,value=40,duration=6,radius=8"),
                out buffPlan, out error), error);
            Assert.Equal(8f, FindPayload(buffPlan, SkillPayloadKind.ApplyBuff).Radius, 3);

            SkillPrimitivePlan cleansePlan;
            Assert.True(SkillPrimitivePlan.TryCompile(
                Row(SkillTargeting.AlliesRadius, "radius=8", SkillDelivery.Instant, "",
                    "cleanse:count=2,type=custom,radius=8"),
                out cleansePlan, out error), error);
            Assert.Equal(8f, FindPayload(cleansePlan, SkillPayloadKind.Cleanse).Radius, 3);
        }

        [Fact]
        public void C12_Executor_SelectsFriendlyPlayersByPayloadRadius()
        {
            // 链尾：两个执行端真的按 payload 半径选友方（消费点存在，不是「放行了但没人读」）
            string src = ReadSource("src/SkillPayloadExecutor.cs");

            string applyBuff = ExtractMethodBody(src, "private static int ExecuteApplyBuff(");
            Assert.Contains("ResolveFriendlyPlayers(ctx, targets, impactCenter, p.Radius)", applyBuff);

            string cleanse = ExtractMethodBody(src, "private static int ExecuteCleanse(");
            Assert.Contains("ResolveFriendlyPlayers(ctx, targets, impactCenter, p.Radius)", cleanse);

            // 同一个私有解析器：radius>0 → 球形查友方；radius=0 → 保留旧的 targeting 路径（旧行为）
            string resolve = ExtractMethodBody(src, "private static List<Player> ResolveFriendlyPlayers(");
            Assert.Contains("if (payloadRadius > 0f)", resolve);
            Assert.Contains("QuerySphereCharacters(", resolve);
        }

        // ============================================================================================
        // C13：dot 收回 stagger / knockback 放行（写了就报红，不再静默无效）
        // ============================================================================================

        [Theory]
        [InlineData("stagger")]
        [InlineData("knockback")]
        public void C13_Dot_StaggerKnockback_RejectedByPerKindWhitelist(string key)
        {
            // 反断言：修前这两个键在 dot 上放行、执行端零消费（DealDotTick 只 WriteDamage）
            List<SkillPayloadSpec> payloads;
            string error;
            Assert.True(SkillParamSyntax.TryParsePayloadList(
                "dot:scale=0.5,duration=4,interval=1,type=poison," + key + "=1.5", out payloads, out error), error);

            Assert.False(SkillParamRules.TryValidatePayload(payloads[0], out error),
                "dot 上的 " + key + " 必须被 per-kind 白名单拒红（否则又是静默无效）");
            Assert.NotNull(error);
            Assert.Contains("不接受参数", error);
            Assert.Contains(key, error);
            // 文案要人话：指出该键被哪些效果块消费，且效果块名必须是中文单源
            // （SkillForgeFieldLabels.PayloadKind），不得把 wire 英文名拼进中文句子。
            // melee-empower-qi S1 起消费方从 1 个变 2 个：damage + launch_projectile（剑气弹体命中的
            // 削韧/击退经子伤害计划消费，spec §3.1.2 键表），文案按枚举序 → 「伤害、发射投射物」。
            // S5a：launch_projectile 运行期已恢复 ⇒ 去掉 R4c 的「（已废弃）」后缀
            //（SkillForgeFieldLabels.PayloadKind 单源，本处只翻期望字串）。
            Assert.Contains("该键只被以下效果块消费：伤害、发射投射物；", error);
            Assert.DoesNotContain("damage", error);
        }

        [Fact]
        public void C13_DotWithStagger_FailsFullCompile()
        {
            // 端到端：整行 CSV 走到计划编译也必须红（保存层、编译层同一把尺子）
            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillPrimitivePlan.TryCompile(
                Row(SkillTargeting.EnemyCirclePoint, "radius=7;range=12", SkillDelivery.PersistentZone,
                    "duration=8;tick_interval=1",
                    "damage:scale=1,type=poison;dot:scale=0.5,duration=4,interval=1,type=poison,stagger=1.5"),
                out plan, out error), "dot 带 stagger 必须编译失败");
            Assert.Contains("stagger", error);
        }

        [Fact]
        public void C13_Dot_OtherKeysStillAllowed()
        {
            // 收放边界：只收 stagger/knockback；其余 dot 键一个都不能少。
            // R3a2：first_tick_delay / falloff / reaction 三键机制已删、白名单也已摘除 ⇒ 不再出现在本串里。
            // R4a：tempo_scale / tempo_duration 亦已真删（CSV 改写 + 白名单摘除）⇒ 同样退出本串。
            List<SkillPayloadSpec> payloads;
            string error;
            Assert.True(SkillParamSyntax.TryParsePayloadList(
                "dot:scale=0.5,duration=4,interval=1,type=poison,composition=fire@0.5+slash@0.5",
                out payloads, out error), error);
            Assert.True(SkillParamRules.TryValidatePayload(payloads[0], out error), error);

            // damage 一侧零影响：stagger/knockback 仍归 damage（收回只发生在 dot 那一支）
            Assert.True(SkillParamSyntax.TryParsePayloadList(
                "damage:scale=1,type=blunt,stagger=1.5,knockback=2", out payloads, out error), error);
            Assert.True(SkillParamRules.TryValidatePayload(payloads[0], out error), error);
        }

        [Fact]
        public void C13_DoTTickStillConsumesNoStagger_ReasonForRemoval()
        {
            // 删键的理由要留证据：逐跳结算里没有 push/stagger 写入点（写了就等于静默无效）
            string src = ReadSource("src/SkillPrimitiveComponents.cs");
            string body = ExtractMethodBody(src, "private void DealDotTick(");
            Assert.Contains("WriteDamage", body);
            Assert.DoesNotContain("m_pushForce", body);
            Assert.DoesNotContain("m_staggerMultiplier", body);
        }

        [Fact]
        public void C13_BaselineCsv_NoDotBlockUsesRemovedKeys()
        {
            // 缺省=旧行为：基线数据里 45 处 dot 块只带 scale/duration/interval/type，
            // 收回放行不改变任何既有行的编译结果（全量编译基线另见 BuffSemanticsChainTests）
            List<ActiveSkillRowV2> rows = LoadActiveRows();
            int dotBlocks = 0;
            foreach (ActiveSkillRowV2 row in rows)
            {
                for (int i = 0; i < row.Payloads.Count; i++)
                {
                    SkillPayloadSpec spec = row.Payloads[i];
                    if (spec.Kind != SkillPayloadKind.Dot) continue;
                    dotBlocks++;
                    Assert.False(spec.Params.Has("stagger"), row.SkillId + " 的 dot 块带了 stagger");
                    Assert.False(spec.Params.Has("knockback"), row.SkillId + " 的 dot 块带了 knockback");
                }
            }
            Assert.True(dotBlocks > 0, "基线数据应当存在 dot 块（否则本断言失去意义）");
        }

        // ============================================================================================
        // C14：ally_damage_share 放行 duration（payload.Duration 兜底分支由此可达）
        // ============================================================================================

        [Fact]
        public void C14_AllyDamageShare_Duration_AllowedByPerKindWhitelist()
        {
            // 修前：payload=ally_damage_share 不接受参数 'duration'
            List<SkillPayloadSpec> payloads;
            string error;
            Assert.True(SkillParamSyntax.TryParsePayloadList(
                "ally_damage_share:ratio=0.4,radius=12,duration=6", out payloads, out error), error);
            Assert.True(SkillParamRules.TryValidatePayload(payloads[0], out error), error);
        }

        [Fact]
        public void C14_Duration_LandsInPayloadPlan()
        {
            // 链中段：duration 必须真的落进 PayloadPlan.Duration（死分支的数据前置条件）
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(
                Row(SkillTargeting.AlliesRadius, "radius=12", SkillDelivery.Instant, "",
                    "ally_damage_share:ratio=0.4,radius=12,duration=6"),
                out plan, out error), error);
            Assert.Equal(6f, FindPayload(plan, SkillPayloadKind.AllyDamageShare).Duration, 3);
        }


        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static PayloadPlan FindPayload(SkillPrimitivePlan plan, SkillPayloadKind kind)
        {
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                if (plan.Payloads[i].Kind == kind) return plan.Payloads[i];
            }
            Assert.Fail("计划里找不到 payload 种类 " + kind);
            return null;
        }

        private static ActiveSkillRowV2 Row(
            SkillTargeting targeting,
            string targetParams,
            SkillDelivery delivery,
            string deliveryParams,
            string payloadRaw)
        {
            List<SkillPayloadSpec> payloads;
            string error;
            Assert.True(SkillParamSyntax.TryParsePayloadList(payloadRaw, out payloads, out error), error);

            SkillParamMap tp;
            SkillParamMap dp;
            Assert.True(SkillParamSyntax.TryParseParamMap(targetParams, out tp, out error), error);
            Assert.True(SkillParamSyntax.TryParseParamMap(deliveryParams, out dp, out error), error);

            return new ActiveSkillRowV2
            {
                SkillId = "CUST_R1B",
                WuhunId = "W01",
                Slot = 1,
                NameBase = "一致性",
                School = "强攻",
                Targeting = targeting,
                TargetParams = tp,
                Delivery = delivery,
                DeliveryParams = dp,
                Payloads = payloads
            };
        }

        private static List<ActiveSkillRowV2> LoadActiveRows()
        {
            var errors = new List<string>();
            List<ActiveSkillRowV2> rows = SkillCsvV2Parser.ParseActiveCsv(ReadDataText(ActiveFile), ActiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static string ReadDataText(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string ExtractMethodBody(string source, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(source, signature);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
