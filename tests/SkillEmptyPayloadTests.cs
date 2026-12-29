using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 机制补齐波 · 批 3 · S1 · P1-7：纯位移（`dash_move`）允许空主载荷（3 例）。
    ///
    /// 规格：mechanism-wave-batch3-spec.md R2 §2.2（T1-T4）/ §6 用例清单。
    /// 口径：
    ///  · 放行面提为集合判据 `SkillPrimitivePlan.EmptyPayloadDeliveries`（{Empower, DashMove}）；
    ///  · `payloads=null` 与空列表**不同义**：null 仍拒（旧的 `Payloads != null` 语义逐字保留）；
    ///  · 其余七种投送形态的「至少一个效果块」硬门逐字不变（既有用例 `NonEmpowerDef_ZeroPayloads_StillRejectedByEmptyPayloadGate`
    ///    用 `Instant` 继续钉住，本文件不重复）；
    ///  · 放行后的作者面提示 = lint 黄 `pure_displacement`（用例 1 同测）。
    /// </summary>
    public sealed class SkillEmptyPayloadTests
    {
        /// <summary>T1：`delivery=dash_move` + `payloads=[]` + distance=8 ⇒ 编译通过，且只位移零载荷；lint 出 `pure_displacement` 黄。</summary>
        [Fact]
        public void DashMove_EmptyPayload_Compiles()
        {
            SkillDefV3 def = DashMoveDef("CUST_EMPTY_DASH");

            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), "纯位移定义编译失败：" + error);
            Assert.NotNull(plan);
            Assert.Empty(plan.Payloads);
            Assert.Equal(SkillDelivery.DashMove, plan.Delivery.Kind);
            Assert.Equal(8f, plan.Delivery.Distance, 3);

            // T4：0 载荷纯位移是合法配置，编辑器/入池门都要用黄字提醒「这条技零效果」（不阻编译）。
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YPureDisplacement
                && i.Severity == SkillDefLintSeverity.Yellow);
            Assert.Equal(0, report.RedCount);
        }

        /// <summary>T2：`payloads=null`（不是空列表）仍被拒 —— 沿用 `Payloads != null` 语义，禁把 null 当空。</summary>
        [Fact]
        public void DashMove_NullPayloads_StillRejected()
        {
            // 直接喂降型后的行：V3 定义侧 Payloads 为 null 时降型会得到空列表，
            // 只有运行时的 ActiveSkillRowV2 才能表达「null」这一档（T2 的判别面就在这里）。
            var row = new ActiveSkillRowV2
            {
                SkillId = "CUST_EMPTY_NULL",
                WuhunId = "W01",
                School = "强攻",
                NameBase = "空载荷 null",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.DashMove,
                DeliveryParams = ParamMap("distance", "8"),
                Payloads = null
            };

            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillPrimitivePlan.TryCompile(row, out plan, out error));
            Assert.Contains("payloads 不能为空", error);
        }

        /// <summary>T3（集合锁）：唯一放行表恰好两项 {Empower, DashMove} + 源码面只有一处定义/一处调用/一处文案。</summary>
        [Fact]
        public void EmptyPayloadDeliveries_AreExactlyTwo()
        {
            Assert.Equal(2, SkillPrimitivePlan.EmptyPayloadDeliveries.Count);
            Assert.Contains(SkillDelivery.Empower, SkillPrimitivePlan.EmptyPayloadDeliveries);
            Assert.Contains(SkillDelivery.DashMove, SkillPrimitivePlan.EmptyPayloadDeliveries);
            Assert.True(SkillPrimitivePlan.IsEmptyPayloadCarrier(SkillDelivery.Empower));
            Assert.True(SkillPrimitivePlan.IsEmptyPayloadCarrier(SkillDelivery.DashMove));
            // 防将来「顺手再放行 instant」：其余有语义的投送全部仍拒（None 也不是候选；R4a 后 multi_hit 已不存在）。
            Assert.False(SkillPrimitivePlan.IsEmptyPayloadCarrier(SkillDelivery.Instant));
            Assert.False(SkillPrimitivePlan.IsEmptyPayloadCarrier(SkillDelivery.Projectile));
            Assert.False(SkillPrimitivePlan.IsEmptyPayloadCarrier(SkillDelivery.ChainJump));
            Assert.False(SkillPrimitivePlan.IsEmptyPayloadCarrier(SkillDelivery.PersistentZone));
            Assert.False(SkillPrimitivePlan.IsEmptyPayloadCarrier(SkillDelivery.ChannelHold));
            Assert.False(SkillPrimitivePlan.IsEmptyPayloadCarrier(SkillDelivery.ReactiveWindow));
            Assert.False(SkillPrimitivePlan.IsEmptyPayloadCarrier(SkillDelivery.None));

            string source = ReadSource("src", "Core", "SkillPrimitivePlan.cs");
            Assert.Equal(1, CountOf(source, "public static readonly IReadOnlyList<SkillDelivery> EmptyPayloadDeliveries"));
            Assert.Equal(1, CountOf(source, "!IsEmptyPayloadCarrier(row.Delivery)"));
            Assert.Equal(1, CountOf(source, "payloads 不能为空"));
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================

        private static SkillDefV3 DashMoveDef(string id)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                // C 平衡批 C3：零代价压力红门（RZeroCostNoPressure）要求主动定义至少一项代价 ⇒ 探针统一给 CD 5
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f,
                SkillId = id,
                WuhunId = "W01",
                School = "强攻",
                Name = "纯位移",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.DashMove,
                Payloads = new List<SkillDefPayloadV3>()
            };
            def.DeliveryParams["distance"] = "8";
            def.DeliveryParams["distance_mode"] = "fixed";
            return def;
        }

        private static SkillParamMap ParamMap(params string[] kv)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i + 1 < kv.Length; i += 2) dict[kv[i]] = kv[i + 1];
            return SkillParamMap.FromDictionary(dict, string.Join(";", dict.Select(x => x.Key + "=" + x.Value)));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray());
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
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
    }
}
