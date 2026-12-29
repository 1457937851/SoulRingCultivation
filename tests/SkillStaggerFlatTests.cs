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
    /// 机制补齐波 · 批 3 · S2 · P1-9：踉跄定值（`damage:stagger_flat`）——4 例。
    ///
    /// 规格：mechanism-wave-batch3-spec.md R2 §3.3（T1-T5）/ §6 用例清单。
    /// 口径：`stagger_flat` 是**点数**（走原版 `Character.AddStaggerDamage` 累积器，达阈值由原版触发硬直），
    /// 与既有 `stagger`（倍率，写进 `HitData.m_staggerMultiplier`）**正交且禁互相代替**；dot 不放行。
    /// 反射单源：`DdStaggerRuntime` 是唯一宿主（`TraversalRuntime` 计数 0）。
    /// </summary>
    public sealed class SkillStaggerFlatTests
    {
        // ============================================================================================
        // ① T1 + 反射单源：点数被解析进强类型字段；反射只有一份、自检只有一处调用
        // ============================================================================================

        [Fact]
        public void StaggerFlat_Parses()
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(Row("damage:scale=1,type=blunt,stagger_flat=25"), out plan, out error), error);

            PayloadPlan p = plan.Payloads[0];
            Assert.True(p.HasStaggerFlat);
            Assert.Equal(25f, p.StaggerFlat, 3);
            // 与倍率通道严格区分：没写 stagger ⇒ 倍率保持「未声明」且缺省 1
            Assert.False(p.HasStagger);
            Assert.Equal(1f, p.StaggerMul, 3);

            // 源码锁（M9-2 判红出口）：反射定义只在单源宿主里出现 1 处；旧宿主里 0 处（禁两份反射）
            string staggerRuntime = ReadSource("src/DdStaggerRuntime.cs");
            Assert.Equal(1, CountOf(staggerRuntime, "private static readonly MethodInfo AddStaggerDamageMethod"));
            Assert.Equal(0, CountOf(ReadSource("src/TraversalRuntime.cs"), "AddStaggerDamageMethod"));
            // 加载期自检仍只有一处调用（TraversalRuntime 转调 DdStaggerRuntime，禁两处自检各留一份）
            Assert.Equal(1, CountOf(ReadSource("src/DouluoDalu.cs"), "ReflectionSelfCheck()"));
            Assert.Equal(1, CountOf(staggerRuntime, "public static IReadOnlyList<string> ReflectionSelfCheck()"));

            // 消费点单源：冲撞/拉拽（TraversalRuntime）与技能载荷（executor）各 1 处转调，禁内联反射
            // 按预留口子同步（2026-12-20，联机同步修复批 G-1 方案 S-2）：executor 改钉 `CoopSyncManager.RouteEnemyStagger(` —
            // 非 owner 端由它转一条 RPC 交 owner 反射累积（owner/离线 仍转调 DdStaggerRuntime.AddPoints，行为同旧）；
            // 原意（消费点单源、禁内联反射）不变：TraversalRuntime 仍钉 AddPoints，executor 不得再直接写 AddPoints。
            Assert.Equal(1, CountOf(ReadSource("src/TraversalRuntime.cs"), "DdStaggerRuntime.AddPoints("));
            Assert.Equal(1, CountOf(ReadSource("src/SkillPayloadExecutor.cs"), "CoopSyncManager.RouteEnemyStagger("));
            Assert.Equal(0, CountOf(ReadSource("src/SkillPayloadExecutor.cs"), "DdStaggerRuntime.AddPoints("));

            // 键名字面量只在常量定义处出现（其它地方一律引用常量）
            Assert.Equal(1, CountOf(ReadSource("src/Core/BuffSemanticsRules.cs"), "\"stagger_flat\""));
        }

        // ============================================================================================
        // ② T5：值域 [0, 1000]（负值 / 超上限硬拒）
        // ============================================================================================

        [Fact]
        public void StaggerFlat_OutOfRange_Rejected()
        {
            foreach (string raw in new[] { "damage:scale=1,stagger_flat=-1", "damage:scale=1,stagger_flat=1001" })
            {
                SkillPrimitivePlan plan;
                string error;
                Assert.False(SkillPrimitivePlan.TryCompile(Row(raw), out plan, out error), raw + " 应被拒");
                Assert.Contains("stagger_flat", error);
            }

            // 边界闭区间：0（关闭）与 1000（上限）都合法
            SkillPrimitivePlan okPlan;
            string okError;
            Assert.True(SkillPrimitivePlan.TryCompile(Row("damage:scale=1,stagger_flat=0"), out okPlan, out okError), okError);
            Assert.True(SkillPrimitivePlan.TryCompile(Row("damage:scale=1,stagger_flat=1000"), out okPlan, out okError), okError);
        }

        // ============================================================================================
        // ③ T4/白名单：dot 不放行 stagger_flat（逐跳只 WriteDamage ⇒ 放行即静默无效）
        // ============================================================================================

        [Fact]
        public void Dot_RejectsStaggerFlat()
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillPrimitivePlan.TryCompile(Row("dot:scale=0.3,stagger_flat=10,duration=3,interval=1"), out plan, out error));
            Assert.Contains("stagger_flat", error);
            // 白名单单源：per-kind 表里 dot 不含本键、damage 含
            Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.Dot, PayloadSemanticsKeys.StaggerFlat));
            Assert.True(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.Damage, PayloadSemanticsKeys.StaggerFlat));
            // 与既有 stagger 同口径（dot 两个都拒）
            Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.Dot, "stagger"));
        }

        // ============================================================================================
        // ④ T3：`stagger`（倍率）与 `stagger_flat`（点数）同写互不覆盖（两条正交通道）
        // ============================================================================================

        [Fact]
        public void StaggerAndFlat_Coexist()
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(Row("damage:scale=1,type=blunt,stagger=2,stagger_flat=25"), out plan, out error), error);

            PayloadPlan p = plan.Payloads[0];
            Assert.True(p.HasStagger);
            Assert.Equal(2f, p.StaggerMul, 3);          // 倍率照旧进 HitData.m_staggerMultiplier
            Assert.True(p.HasStaggerFlat);
            Assert.Equal(25f, p.StaggerFlat, 3);        // 点数另走累积器
            // 两条字段各存各的：改了任一条不影响另一条（结构上防「复用 stagger」的实现）
            Assert.NotEqual(p.StaggerMul, p.StaggerFlat);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static ActiveSkillRowV2 Row(string payloadRaw)
        {
            List<SkillPayloadSpec> payloads;
            string error;
            Assert.True(SkillParamSyntax.TryParsePayloadList(payloadRaw, out payloads, out error), error);

            var target = SkillParamMap.FromDictionary(
                new Dictionary<string, string>(StringComparer.Ordinal) { { "radius", "5" } }, "radius=5");
            return new ActiveSkillRowV2
            {
                SkillId = "CUST_S2_STAGGER_FLAT",
                WuhunId = "W03",
                Slot = 4,
                NameBase = "S2削韧点",
                School = "强攻",
                Targeting = SkillTargeting.EnemyCircleSelf,
                TargetParams = target,
                Delivery = SkillDelivery.Instant,
                DeliveryParams = SkillParamMap.Empty,
                Payloads = payloads
            };
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
            {
                count++;
                i += needle.Length;
            }
            return count;
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
