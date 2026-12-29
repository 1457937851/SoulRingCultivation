using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 医域（治疗箭持续回复领域）面收口锁（legacy 退役批·R3c）。
    ///
    /// <para><b>机制已整删</b>（零数据零消费）：<c>SkillHealZoneRules</c>（TryResolveZone / BuildZonePlan /
    /// ResolveDuration / IsEnabled / 三常量）、<c>HealZoneParams</c> 解析包、<c>SkillEntityParamsBundle.HealZone</c>、
    /// 命中钩子 <c>CombatPatches.ExecuteAttackPayload</c> 的领域分支与 <c>SpawnHealZone</c>、计划派生壳
    /// （<c>SkillPrimitivePlan.WithZoneShell</c> ×2 / <c>PayloadPlan.WithTiming</c>）。数据面在 R1b 已按
    /// A11 甲瞬时治疗改写（W07_A08a：amount 60 / zone_duration 键删），本批只清代码。</para>
    ///
    /// <para><b>保留面（禁删）</b>：① <b>payload `radius` 例外活键</b>——W07_A08a 的
    /// <c>heal_resource.radius=4</c> 是 A11-1b 拍板的唯一例外，运行期由
    /// <c>SkillPayloadExecutor.ResolveFriendlyPlayers(p.Radius)</c> 消费（本类锁它的值与双落点同值）；
    /// ② <b>zone 投送治疗圈</b>走既有 <c>delivery.zone</c>（PersistentZone + tick_interval）计价键，
    /// 与本批删掉的「命中派生域」是两条路径——后者不带 def 投送位，前者才是作者面正路。</para>
    ///
    /// <para><b>语法留口</b>：<c>`zone_duration`</c> 仍留在三链登记（全局键表 / per-kind 只归 heal_resource /
    /// 数值键集），只为 v3 冻结件 W07_A08a 仍写该键（golden oracle 对照组）与旧库解析容忍，**运行期零消费**；
    /// 真删归 R4 留口键清账批。</para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillHealZoneTests : IDisposable
    {
        public void Dispose()
        {
            SkillEmpowerPayloadRegistry.Clear();
            SkillEmpowerRuntime.ClearAll();
            SkillEntityParamsCache.Clear();
        }

        // ============================================================================================
        // ① 机制删：类型 / 成员 / 调用点全零（负锁，删不干净必红）
        // ============================================================================================

        /// <summary>
        /// 规则类型整删：程序集里不再有 <c>SkillHealZoneRules</c> / <c>HealZoneParams</c>；
        /// 计划派生壳（<c>WithZoneShell</c> ×2 / <c>WithTiming</c>）与实体参数包字段（<c>HealZone</c>）一并消失。
        /// </summary>
        [Fact]
        public void Removed_RulesTypesAndPlanShells_AreGone()
        {
            Assembly asm = typeof(SkillDefV3).Assembly;
            Assert.Null(asm.GetType("DouluoDalu.SkillHealZoneRules", false));
            Assert.Null(asm.GetType("DouluoDalu.HealZoneParams", false));

            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (MethodInfo m in typeof(SkillPrimitivePlan).GetMethods(any))
                Assert.NotEqual("WithZoneShell", m.Name);
            foreach (MethodInfo m in typeof(PayloadPlan).GetMethods(any))
                Assert.NotEqual("WithTiming", m.Name);

            foreach (FieldInfo f in typeof(SkillEntityParamsBundle).GetFields(any))
                Assert.NotEqual("HealZone", f.Name);
            foreach (PropertyInfo p in typeof(SkillEntityParamsBundle).GetProperties(any))
                Assert.NotEqual("HealZone", p.Name);
        }

        /// <summary>
        /// 源码面零残留：<c>src/</c> 全部 <c>.cs</c>（**去注释后**）不含机制入口标记；
        /// 规则文件本身不存在；命中钩子不再有领域分支（判据/派生/派生失败回落整段消失）。
        /// </summary>
        [Fact]
        public void Removed_NoMechanismTokensInSource_AndNoRuleFile()
        {
            string root = RepoRoot();
            Assert.False(File.Exists(Path.Combine(root, "src", "Core", "SkillHealZoneRules.cs")),
                "SkillHealZoneRules.cs 应已整删");

            string[] tokens = { "SkillHealZoneRules", "HealZoneParams", "SpawnHealZone", "TryResolveZone", "BuildZonePlan" };
            var offenders = new List<string>();
            foreach (string file in Directory.GetFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
            {
                string code = SourceLockKit.StripComments(File.ReadAllText(file));
                foreach (string token in tokens)
                {
                    if (code.IndexOf(token, StringComparison.Ordinal) >= 0)
                        offenders.Add(Path.GetFileName(file) + "::" + token);
                }
            }
            Assert.Empty(offenders);
        }

        /// <summary>
        /// 命中钩子形状锁：<c>ExecuteAttackPayload</c> 里直接落一次性执行链（无「先判领域并 return」分支），
        /// 且弹射段仍排在主载荷之后（删领域分支不得顺手改坏既有顺序）。
        /// </summary>
        [Fact]
        public void Removed_HitHookGoesStraightToOneShot()
        {
            string body = SourceLockKit.ExtractMethodBodyCode(
                SourceLockKit.StripComments(ReadSource("src", "CombatPatches.cs")),
                "private static void ExecuteAttackPayload(");

            Assert.DoesNotContain("TryResolveZone", body);
            Assert.DoesNotContain("BuildZonePlan", body);

            int oneShot = body.IndexOf("SkillPayloadExecutor.ExecutePayloads(ctx, payloadTargets, center, 1f)", StringComparison.Ordinal);
            int bounce = body.IndexOf("ExecuteBouncePayloads(player, soul, plan, payloadTargets, center, hit, used, ref launchesThisHit);", StringComparison.Ordinal);
            Assert.True(oneShot > 0, "一次性执行链丢失");
            Assert.True(bounce > oneShot, "弹射段必须排在主载荷之后");
        }

        // ============================================================================================
        // ② 语法留口：zone_duration 仍在册（冻结件解析容忍），但运行期零消费
        // ============================================================================================

        /// <summary>
        /// 留口键三链登记仍在（全局键表 / per-kind 只归 heal_resource / 数值键集），中文标签不回落 wire，
        /// 且不进八键种子清单。删除机制时**禁连带摘掉登记**：v3 冻结件 W07_A08a 仍写该键，
        /// 摘掉会让 golden oracle 的对照组整行解析失败（fail-closed）。
        /// </summary>
        [Fact]
        public void LeaveOnly_ZoneDurationKeyStaysRegisteredAcrossChains()
        {
            string key = SkillEntityParamKeys.ZoneDuration;
            Assert.Equal("zone_duration", key);

            Assert.Contains(key, SkillParamRules.PayloadParamKeys);
            Assert.True(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.HealResource, key));
            Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.Damage, key));
            Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.ApplyBuff, key));
            Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.Dot, key));

            Assert.True(SkillParamRules.IsNumericParamKey(key));
            Assert.False(SkillParamRules.IsFlagParamKey(key));
            Assert.NotEqual(key, SkillForgeFieldLabels.ParamKey(key));
            Assert.DoesNotContain(key, SkillEntityParamKeys.All);
        }

        /// <summary>语法层行为锚点：heal_resource 放行（冻结件要能解析）、damage 必拒。</summary>
        [Fact]
        public void LeaveOnly_AllowedOnHeal_RejectedOnDamage()
        {
            Assert.True(SkillParamRules.TryValidatePayload(HealPayloadWithZone("8"), out string ok), ok);
            Assert.Null(ok);

            var bad = new SkillPayloadSpec(SkillPayloadKind.Damage, MapOf(
                "scale", "1",
                SkillEntityParamKeys.ZoneDuration, "8"), "");
            Assert.False(SkillParamRules.TryValidatePayload(bad, out string error));
            Assert.Contains(SkillEntityParamKeys.ZoneDuration, error);
        }

        /// <summary>
        /// 数据面零声明：随包 v4 与 v3 源库**各 0 行**写 <c>zone_duration</c>（R1b 已改甲瞬时治疗）；
        /// v3 冻结件仍留 1 行（golden 对照组的字节副本，禁改）——这正是它只能「留口」不能真删的原因。
        /// </summary>
        [Fact]
        public void LeaveOnly_ZeroDeclarationsInV4AndV3Source_FrozenKeepsOne()
        {
            Assert.Equal(0, CountZoneDurationInFile(Path.Combine("data", CoreTableCatalog.BuiltinLibraryFiles[0])));
            Assert.Equal(0, CountZoneDurationInFile(Path.Combine("dev", "migration", "skill_baseline_v3.json")));
            Assert.Equal(1, CountZoneDurationInFile(Path.Combine("dev", "migration", "golden", "skill_baseline_v3_frozen.json")));
        }

        // ============================================================================================
        // ③ 保留面：W07 payload `radius` 例外活键 + zone 投送治疗圈 + 扣次顺序
        // ============================================================================================

        /// <summary>
        /// W07_A08a 的形状锁（legacy 退役批·R1b · A11 甲瞬时治疗，R3c 复核）：
        /// empower + attack_payload=heal_resource{amount=60, **radius=4 保留**}，无 `zone_duration`；
        /// targeting 重构为 `enemy_circle_self` + `target_params{radius=4, creature_filter=friendly}`；
        /// 窗口 count/1；文案为瞬时友方圈治疗 60（半径 4）。
        /// </summary>
        [Fact]
        public void Builtin_W07A08a_IsInstantFriendlyCircleHeal()
        {
            SkillDefV3 def = FindBuiltin("W07_A08a");
            Assert.NotNull(def);
            Assert.Equal(SkillDelivery.Empower, def.Delivery);
            Assert.NotNull(def.Empower);
            Assert.NotNull(def.Empower.AttackPayload);
            Assert.Equal(SkillPayloadKind.HealResource, def.Empower.AttackPayload.Kind);

            Dictionary<string, string> p = def.Empower.AttackPayload.Params;
            Assert.Equal("hp", p["resource"]);
            Assert.Equal("120", p["amount"]);   // [规格同步 · 2026-12-25 组合拳批] Step2 60→120
            // A11-1b 唯一例外：payload radius 是**活键**（运行期 ResolveFriendlyPlayers(p.Radius) 消费），禁删。
            Assert.Equal("4", p["radius"]);
            Assert.False(p.ContainsKey(SkillEntityParamKeys.ZoneDuration), "8 秒医域已退役，zone_duration 禁回添");
            Assert.False(p.ContainsKey("duration"));

            Assert.Equal(SkillTargeting.EnemyCircleSelf, def.Targeting);
            Assert.Equal("4", def.TargetParams["radius"]);
            Assert.Equal("friendly", def.TargetParams["creature_filter"]);
            Assert.False(def.TargetParams.ContainsKey("range"));
            Assert.False(def.TargetParams.ContainsKey("center"));

            Assert.Equal(SkillDefWindowType.Count, def.Empower.WindowType);
            Assert.Equal(1, def.Empower.WindowCount);

            Assert.False(def.DescAuto);
            string desc = def.DisplayDesc ?? "";
            Assert.DoesNotContain("缺口占位", desc);
            Assert.DoesNotContain("回复领域", desc);
            Assert.DoesNotContain("8 秒", desc);
            Assert.Contains("120", desc);   // [规格同步 · 2026-12-25 组合拳批] 描述同步 60→120
            Assert.Contains("4 米", desc);
        }

        /// <summary>
        /// payload `radius` 消费链仍在（保活键的机械证据）：执行器按 <c>p.Radius</c> 选友方，
        /// 选空时按 targeting 半径兜底——删机制不得连带删这条消费链。
        /// </summary>
        [Fact]
        public void Retain_PayloadRadiusStillConsumedByFriendlyResolver()
        {
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            Assert.Contains("ResolveFriendlyPlayers(", executor);
            Assert.Contains("p.Radius", executor);
            Assert.Contains("DdHealAlly", executor);
            // 兜底口径仍在（targeting 不是 allies_radius 时把施法者塞进受疗集合）
            Assert.Contains(
                "if (result.Count == 0 && ctx.Plan.Targeting.Kind != SkillTargeting.AlliesRadius && ctx.Caster != null && !ctx.Caster.IsDead())",
                executor);
        }

        /// <summary>
        /// zone 投送治疗圈（保留面，非本批删除对象）：<c>delivery.zone</c> 的每秒脉冲仍走
        /// <c>PulseAll</c> → 既有 <c>ExecutePayloads</c>，与「命中派生域」是两条路径。
        /// </summary>
        [Fact]
        public void Retain_ZoneDeliveryPulseStillRunsExistingExecutor()
        {
            string zone = ReadSource("src", "SkillPrimitiveComponents.cs");
            string pulse = SourceLockKit.ExtractMethodBody(zone,
                "private void PulseAll(SkillPayloadTimingPhase phase = SkillPayloadTimingPhase.PerTick)");
            Assert.Contains("SkillTargetProvider.QuerySphereCharacters(_ctx.Caster, transform.position, _radius)", pulse);
            Assert.Contains("timing: phase", pulse);
            Assert.Contains("_nextTickAt = now + _tickInterval;", zone);
            Assert.Contains("PulseAll();", zone);
        }

        /// <summary>
        /// 扣次仍在唯一扣次点（钩子入口 CollectCarryHits），且排在 ExecuteAttackPayload 之前
        /// （删领域分支不得把扣次挪位 ⇒ 一次命中仍只扣一次）。
        /// </summary>
        [Fact]
        public void Retain_ConsumeStaysBeforeAttackPayload()
        {
            string patches = ReadSource("src", "CombatPatches.cs");
            int empowerPatch = patches.IndexOf("public static class PatchCombatEmpowerHit", StringComparison.Ordinal);
            Assert.True(empowerPatch > 0, "找不到赋能命中补丁类");
            string body = SourceLockKit.ExtractMethodBody(patches,
                "static void Postfix(Character __instance, HitData hit, bool __runOriginal)", empowerPatch);

            int collect = body.IndexOf("SkillEmpowerRuntime.CollectCarryHits(", StringComparison.Ordinal);
            int execute = body.IndexOf("ExecuteAttackPayload(", StringComparison.Ordinal);
            Assert.True(collect > 0, "扣次入口丢失");
            Assert.True(execute > collect, "ExecuteAttackPayload 必须排在扣次之后（一次命中一次）");
        }

        // ============================================================================================
        // ④ desc 残债清账：payload radius 搬到 target_params 后仍要说「给友军」
        // ============================================================================================

        /// <summary>
        /// 「给友军」括注恢复（spec §9 item5 残债）：<c>heal_resource.radius</c> 键按单宿归搬进
        /// <c>target_params.radius</c>（R1b §4.2）后，原来的「同值才抑」触发键消失、heal 句退化成
        /// 「回复 N 生命」而丢掉友军事实。本批在生成器补一条 **targeting 层判据** 回落：
        /// 目标层确为友军半径圈 ⇒ heal 句仍说「给友军」，半径事实由目标层那一句独担（不重复）。
        /// 覆盖库内两条 auto 行：W10_A07a（8 米）与 W17_A06a（10 米）。
        /// </summary>
        [Fact]
        public void Desc_HealSaysFriendly_WhenPayloadRadiusMovedToTargeting()
        {
            SkillDefV3 w10 = FindBuiltin("W10_A07a");
            Assert.True(w10.DescAuto);
            string d10 = SkillForgeDescription.Generate(w10);
            // [规格同步 · 2026-12-25 组合拳批] W10_A07a 45→90 / W17_A06a 25→50
            Assert.Contains("回复 90 生命给友军", d10);
            Assert.Contains("半径 8 米内的友军", d10);
            Assert.DoesNotContain("（8 米内的友军）", d10);   // 半径不在 heal 句重复（几何单源 = 目标层）

            SkillDefV3 w17 = FindBuiltin("W17_A06a");
            Assert.True(w17.DescAuto);
            string d17 = SkillForgeDescription.Generate(w17);
            Assert.Contains("回复 50 生命给友军", d17);
            Assert.Contains("半径 10 米内的友军", d17);
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================

        private int CountZoneDurationInFile(string relativePath)
        {
            string text = ReadSource(relativePath.Split(new[] { Path.DirectorySeparatorChar, '/' }, StringSplitOptions.RemoveEmptyEntries));
            int n = 0, i = 0;
            while ((i = text.IndexOf(SkillEntityParamKeys.ZoneDuration, i, StringComparison.Ordinal)) >= 0)
            {
                n++;
                i += SkillEntityParamKeys.ZoneDuration.Length;
            }
            return n;
        }

        private static SkillPayloadSpec HealPayloadWithZone(string seconds)
        {
            return new SkillPayloadSpec(SkillPayloadKind.HealResource, MapOf(
                "resource", "hp", "amount", "15", "radius", "4",
                SkillEntityParamKeys.ZoneDuration, seconds), "");
        }

        private static SkillParamMap MapOf(params string[] pairs)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i + 1 < pairs.Length; i += 2) dict[pairs[i]] = pairs[i + 1];
            return SkillParamMap.FromDictionary(dict, "");
        }

        private static List<SkillDefV3> LoadBuiltinDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "随包内置库加载失败: " + result.Error);
            return new List<SkillDefV3>(result.Defs);
        }

        private static SkillDefV3 FindBuiltin(string skillId)
        {
            List<SkillDefV3> defs = LoadBuiltinDefs();
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i] != null && string.Equals(defs[i].SkillId, skillId, StringComparison.Ordinal)) return defs[i];
            }
            return null;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
