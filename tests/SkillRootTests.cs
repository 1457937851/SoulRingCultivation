using System;
using System.Collections.Generic;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 批 3 · S3 · P1-4：束缚/定身减益（`apply_debuff:stat=root`）——本批唯一带 RPC + ZDO 的高危项。
    ///
    /// 锁面（规格 §4.5 六例，B3 后重编）：
    ///   ① 词表末位 + 双向 parse；
    ///   ② 幅度钳制（1..100，>100 钳 100，脏/负回 0）；
    ///   ③ Root 进 control_dr 闭集（不注册 = 无限硬控后门）；
    ///   ④ 部分值落点裁决（纯函数 RouteOf ⇒ Component / Slow / None）；
    ///   ⑤ 施加门序三情形（player/tamed/dead 纯函数镜像）；
    ///   ⑥ lint 黄 root_value_not_full 命中/不命中一次断言。
    /// 宿主面（组件每帧清零 / RPC 注册 / ZDO 读写 / cleanse 清单）以源码锁钉在测试 ④⑤ 尾部（不另立 Fact，保 6 例预算）。
    /// </summary>
    public sealed class SkillRootTests
    {
        [Fact]
        public void Vocabulary_HasRoot()
        {
            Assert.Equal(8, SkillDebuffVocabulary.Names.Count);
            Assert.Equal("root", SkillDebuffVocabulary.Names[7]);

            SkillDebuffKind kind;
            Assert.True(SkillDebuffVocabulary.TryParse("root", out kind));
            Assert.Equal(SkillDebuffKind.Root, kind);
            Assert.Equal("root", SkillDebuffVocabulary.ToWire(kind));
            Assert.True(SkillDebuffVocabulary.TryParse("slow", out kind));   // 旧七词仍可解析
            Assert.False(SkillDebuffVocabulary.TryParse("bind", out kind));  // 禁第二同义值（统一映射 root）
        }

        [Fact]
        public void RootValue_Clamped()
        {
            Assert.Equal(1f, SkillRootRules.ClampPct(1f));
            Assert.Equal(100f, SkillRootRules.ClampPct(100f));
            Assert.Equal(100f, SkillRootRules.ClampPct(150f));   // >100 钳 100
            Assert.Equal(0f, SkillRootRules.ClampPct(-5f));
            Assert.Equal(0f, SkillRootRules.ClampPct(float.NaN));
            Assert.Equal(0f, SkillRootRules.ClampPct(float.PositiveInfinity));
            Assert.Equal(70f, SkillRootRules.ClampPct(70f));
        }

        [Fact]
        public void ControlDr_RootCounts()
        {
            // B3② 的后门锁：root 必须进 IsControlKind 闭集（吃 DR 递减），否则绕过递减成无限硬控
            Assert.True(SkillControlDrRules.IsControlKind(SkillDebuffKind.Root));
            Assert.True(SkillControlDrRules.IsControlKind(SkillDebuffKind.Slow));
            Assert.True(SkillControlDrRules.IsControlKind(SkillDebuffKind.Stun));
            Assert.False(SkillControlDrRules.IsControlKind(SkillDebuffKind.Vulnerable));
            Assert.False(SkillControlDrRules.IsControlKind(SkillDebuffKind.Dot));
            Assert.False(SkillControlDrRules.IsControlKind(SkillDebuffKind.ArmorBreak));
        }

        [Fact]
        public void ApplyRoot_PartialValue_DegradesToSlow()
        {
            // B3③：value≥100 ⇒ 清零组件；0<value<100 ⇒ 退化为 ApplySlow 同通道（不是「组件按比例缩放」）
            Assert.Equal(RootRoute.Component, SkillRootRules.RouteOf(100f));
            Assert.Equal(RootRoute.Component, SkillRootRules.RouteOf(150f));   // 钳后仍是组件
            Assert.Equal(RootRoute.Slow, SkillRootRules.RouteOf(70f));
            Assert.Equal(RootRoute.Slow, SkillRootRules.RouteOf(0.5f));
            Assert.Equal(RootRoute.None, SkillRootRules.RouteOf(0f));
            Assert.Equal(RootRoute.None, SkillRootRules.RouteOf(float.NaN));
        }

        [Fact]
        public void ApplyRoot_EarlyExit()
        {
            // B3⑤：player/tamed/dead 三情形（ApplyStun 早退口径）；Core 只锁纯函数，宿主门序由源码锁钉住
            Assert.True(SkillRootRules.ShouldSkip(true, false, false));
            Assert.True(SkillRootRules.ShouldSkip(false, true, false));
            Assert.True(SkillRootRules.ShouldSkip(false, false, true));
            Assert.False(SkillRootRules.ShouldSkip(false, false, false));

            // 宿主面源码锁：ApplyRoot 的门序三情形 + Root 进 cleanse 清单 + RPC 注册/处理器唯一 + ZDO 写读各一
            string buffs = SourceLockKit.StripComments(Read("src/DdBuffs.cs"));
            string applyBody = SourceLockKit.ExtractMethodBody(buffs, "public static void ApplyRoot(");
            Assert.Contains("SkillRootRules.ShouldSkip(", applyBody);
            Assert.Contains("CoopSyncManager.RouteEnemyRoot(", applyBody);
            Assert.Contains("DdEnemyRoot", applyBody);
            Assert.Equal(1, CountOf(buffs, "RemoveComponentDebuffs<DdEnemyRoot>("));

            string coop = SourceLockKit.StripComments(Read("src/CoopSyncManager.cs"));
            Assert.Equal(1, CountOf(coop, "\"DdRootEnemy\", RPC_RootEnemy)"));
            Assert.Equal(1, CountOf(coop, "private static void RPC_RootEnemy("));
            Assert.Equal(1, CountOf(coop, "zdo.Set(\"dd_debuff_root\","));
            Assert.Equal(1, CountOf(coop, "zdo.Set(\"dd_debuff_root_until\","));

            Assert.Equal(1, CountOf(buffs, "zdo.GetFloat(\"dd_debuff_root\","));
            Assert.Equal(1, CountOf(buffs, "zdo.GetFloat(\"dd_debuff_root_until\","));

            string executor = SourceLockKit.StripComments(Read("src/SkillPayloadExecutor.cs"));
            Assert.Equal(1, CountOf(executor, "case SkillDebuffKind.Root:"));

            string dr = SourceLockKit.StripComments(Read("src/Core/SkillControlDrRules.cs"));
            Assert.Equal(1, CountOf(dr, "case SkillDebuffKind.Root:"));
        }

        [Fact]
        public void RootValue_NotFull_LintYellow()
        {
            SkillDefLintIssue partial = FindCode(
                SkillDefV3Lint.LintSingle(DebuffDef("CUST_RT_70", "root", "70")),
                SkillDefV3Lint.YRootValueNotFull);
            Assert.NotNull(partial);
            Assert.Equal(SkillDefLintSeverity.Yellow, partial.Severity);

            SkillDefLintIssue over = FindCode(
                SkillDefV3Lint.LintSingle(DebuffDef("CUST_RT_120", "root", "120")),
                SkillDefV3Lint.YRootValueNotFull);
            Assert.NotNull(over);

            // 满值 / 不写 value ⇒ 不报
            Assert.Null(FindCode(
                SkillDefV3Lint.LintSingle(DebuffDef("CUST_RT_100", "root", "100")),
                SkillDefV3Lint.YRootValueNotFull));
            var noValue = new SkillDefV3
            {
                Kind = SkillDefKind.Active, SkillId = "CUST_RT_NV", WuhunId = "W01", School = "控制",
                Name = "束缚测试", Enabled = true, Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = SkillDelivery.Instant, Cd = 5f, CostSpirit = 10f, DefVersion = 3
            };
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            p.Params["stat"] = "root";
            p.Params["duration"] = "6";
            noValue.Payloads.Add(p);
            Assert.Null(FindCode(SkillDefV3Lint.LintSingle(noValue), SkillDefV3Lint.YRootValueNotFull));
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================

        private static SkillDefV3 DebuffDef(string skillId, string stat, string value)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W01",
                School = "控制",
                Name = "束缚测试技",
                Enabled = true,
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = SkillDelivery.Instant,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3
            };
            var debuff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            debuff.Params["stat"] = stat;
            debuff.Params["value"] = value;
            debuff.Params["duration"] = "6";
            def.Payloads.Add(debuff);
            return def;
        }

        private static SkillDefLintIssue FindCode(SkillDefLintReport report, string code)
        {
            if (report == null || report.Issues == null) return null;
            foreach (var issue in report.Issues)
            {
                if (issue.Code == code) return issue;
            }
            return null;
        }

        private static string Read(string path, [System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = System.IO.Path.GetDirectoryName(testFile);
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(dir ?? ".", ".."));
            string full = System.IO.Path.Combine(root, path.Replace('/', System.IO.Path.DirectorySeparatorChar));
            Assert.True(System.IO.File.Exists(full), "找不到源码：" + full);
            return System.IO.File.ReadAllText(full);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += needle.Length;
            }
            return count;
        }
    }
}
