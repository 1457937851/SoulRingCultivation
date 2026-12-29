using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// P2 波 · 片 1b · P2-9「随机元素（每次施放随机）」锁定测试（p2-wave-spec §7.6）。
    ///
    /// 分三层：
    /// ① 抽签数学（SkillVariantRules）—— 边界/钳制/去重/可掷判据真值表；
    /// ② 计划重建保真 —— PayloadPlan 逐字段复制（只换 DamageType + TypeRaw）、
    ///    RolledElement 在年份/质量重建链里不被吃掉（反射锁，漏承即红）；
    /// ③ 源码锁 —— 插点顺序（M1 质量之后、NotePlan 之前）、调用点恰 1 处、空放 fallback 段 0 处、
    ///    random_variant 字面量收敛、Core 侧零 UnityEngine.Random。
    /// 源码锁统一先剔注释（仓库教训：注释里的同样字样会误命中）。
    /// </summary>
    public sealed class SkillVariantRulesTests
    {
        // ============================================================================================
        // ① 抽签数学（规格 §7.6 用例 1-7）
        // ============================================================================================

        [Fact]
        public void PickIndex_UniformBoundaries()
        {
            // roll=0 ⇒ 首项；roll→1 的临界 ⇒ 末项；四等分逐格命中（均匀性的可验证形式）
            Assert.Equal(0, SkillVariantRules.PickIndex(4, 0f));
            Assert.Equal(0, SkillVariantRules.PickIndex(4, 0.24f));
            Assert.Equal(1, SkillVariantRules.PickIndex(4, 0.25f));
            Assert.Equal(2, SkillVariantRules.PickIndex(4, 0.5f));
            Assert.Equal(3, SkillVariantRules.PickIndex(4, 0.75f));
            Assert.Equal(3, SkillVariantRules.PickIndex(4, 0.999f));
            // 单候选恒 0（T3 的「组内只剩 1 条」退化形态）
            Assert.Equal(0, SkillVariantRules.PickIndex(1, 0.999f));
        }

        [Fact]
        public void PickIndex_CountZero_MinusOne()
        {
            Assert.Equal(-1, SkillVariantRules.PickIndex(0, 0.5f));
            Assert.Equal(-1, SkillVariantRules.PickIndex(-3, 0.5f));
        }

        [Fact]
        public void PickIndex_RollOutOfRange_Clamped()
        {
            // 越界不越界、不抛：1.0 不得得到 count；负数/Nan 归 0
            Assert.Equal(3, SkillVariantRules.PickIndex(4, 1f));
            Assert.Equal(0, SkillVariantRules.PickIndex(4, -0.25f));
            Assert.Equal(0, SkillVariantRules.PickIndex(4, float.NaN));
            Assert.Equal(3, SkillVariantRules.PickIndex(4, 12f));
        }

        [Fact]
        public void CanRoll_FalseWhenNoGroup()
        {
            // 组名为空 ⇒ 无兄弟可抽（哪怕标了 random_variant、哪怕候选数是 4）
            Assert.False(SkillVariantRules.CanRoll("", true, 4));
            Assert.False(SkillVariantRules.CanRoll(null, true, 4));
        }

        [Fact]
        public void CanRoll_FalseWhenSingleSibling()
        {
            // 候选 <2 = 抽也抽不出别的（T3：组内只剩 1 条可用 ⇒ 恒取该条）
            Assert.False(SkillVariantRules.CanRoll("W10_A01", true, 1));
            Assert.False(SkillVariantRules.CanRoll("W10_A01", true, 0));
            // 正控：组 + 开关 + ≥2 候选才可抽
            Assert.True(SkillVariantRules.CanRoll("W10_A01", true, 2));
        }

        [Fact]
        public void CanRoll_FalseWhenFlagOff()
        {
            // 未标 random_variant ⇒ 逐字节旧行为（515 库里其余 118 条带 variant_group 的定义走这条，T4）
            Assert.False(SkillVariantRules.CanRoll("W10_A01", false, 4));
        }

        [Fact]
        public void RollDamageType_DeterministicByRoll()
        {
            var types = new List<string> { "fire", "frost", "lightning", "poison" };
            Assert.Equal("fire", SkillVariantRules.RollDamageType(types, 0f));
            Assert.Equal("frost", SkillVariantRules.RollDamageType(types, 0.25f));
            Assert.Equal("poison", SkillVariantRules.RollDamageType(types, 0.999f));
            // 去重保序：重复项不得让某元素抽中概率翻倍
            var dup = new List<string> { "fire", "fire", "frost" };
            Assert.Equal("frost", SkillVariantRules.RollDamageType(dup, 0.5f));
            // 中性：空表 / null ⇒ ""
            Assert.Equal("", SkillVariantRules.RollDamageType(null, 0.5f));
            Assert.Equal("", SkillVariantRules.RollDamageType(new List<string>(), 0.5f));
        }

        // ============================================================================================
        // ② 计划重建保真
        // ============================================================================================

        /// <summary>
        /// 用例 8（注册面）：同组兄弟的 damage/dot 元素去重保序进候选表；单条组 / 组空一律不注册（中性）。
        /// 负控：把 random_variant 翻 false ⇒ 注册数必须归零（证明注册不是「看到 variant_group 就注册」）。
        /// </summary>
        [Fact]
        public void Registry_CollectsSiblingElementsAndSkipsNeutral()
        {
            var defs = new List<SkillDefV3>
            {
                DamageDef("CUST_RV_A", "W10_X01", "fire", randomVariant: true),
                DamageDef("CUST_RV_B", "W10_X01", "frost", randomVariant: true),
                DamageDef("CUST_RV_C", "W10_X01", "fire", randomVariant: true),      // 与 A 同元素 ⇒ 去重后只剩两种
                DamageDef("CUST_RV_LONE", "W10_X02", "poison", randomVariant: true), // 单条组 ⇒ 不注册
                DamageDef("CUST_RV_OFF", "W10_X03", "fire", randomVariant: false),   // 未标 ⇒ 不注册
                DamageDef("CUST_RV_OFF2", "W10_X03", "frost", randomVariant: false),
            };

            SkillVariantElementRegistry.Clear();
            var diagnostics = new List<string>();
            int applied = SkillVariantElementRegistry.Register(defs, diagnostics);
            // A / B / C 三条都标了 random_variant 且在同一个有 2 种元素的组里 ⇒ 三条都注册（学到哪条都能抽）
            Assert.Equal(3, applied);
            Assert.True(SkillVariantElementRegistry.Count == 3);

            IReadOnlyList<string> types;
            Assert.True(SkillVariantElementRegistry.TryGetCandidates("CUST_RV_A", out types));
            Assert.Equal(new[] { "fire", "frost" }, types);
            Assert.True(SkillVariantElementRegistry.TryGetCandidates("CUST_RV_B", out types));
            Assert.Equal(new[] { "fire", "frost" }, types);
            // C 与 A 同元素：它自己的载荷不重复计，候选集 = 同组去重后的两种
            Assert.True(SkillVariantElementRegistry.TryGetCandidates("CUST_RV_C", out types));
            Assert.Equal(new[] { "fire", "frost" }, types);
            Assert.False(SkillVariantElementRegistry.TryGetCandidates("CUST_RV_LONE", out types));
            Assert.False(SkillVariantElementRegistry.TryGetCandidates("CUST_RV_OFF", out types));
            // 单条组要留下诊断（不静默：标了却不生效必须可查）
            Assert.Contains(diagnostics, d => d.Contains("CUST_RV_LONE"));

            // 负控（防「看到 variant_group 就注册」）：全组翻 false ⇒ 零注册
            var offDefs = new List<SkillDefV3>
            {
                DamageDef("CUST_RV_A", "W10_X01", "fire", randomVariant: false),
                DamageDef("CUST_RV_B", "W10_X01", "frost", randomVariant: false),
            };
            SkillVariantElementRegistry.Clear();
            Assert.Equal(0, SkillVariantElementRegistry.Register(offDefs, diagnostics));
            SkillVariantElementRegistry.Clear();
        }

        /// <summary>
        /// 用例 9（重建面）：只有 damage/dot 载荷换元素；其它载荷原引用不变；无元素载荷的计划中性返回。
        /// </summary>
        [Fact]
        public void ApplyRolledElement_RebuildsOnlyElementBearingPayloads()
        {
            SkillPrimitivePlan plan = Compile(MixedDef());

            SkillPrimitivePlan rolled = SkillVariantRules.ApplyRolledElement(plan, "frost");
            Assert.NotSame(plan, rolled);
            Assert.Equal("frost", rolled.RolledElement);
            Assert.Equal(2, rolled.Payloads.Count);

            // damage 块：只换类型（数值一栏不许动）
            PayloadPlan dmg = rolled.Payloads[0];
            Assert.Equal(SkillDamageType.Frost, dmg.DamageType);
            Assert.Equal("frost", dmg.TypeRaw);
            Assert.Equal(plan.Payloads[0].Scale, dmg.Scale);
            Assert.Equal(plan.Payloads[0].Value, dmg.Value);
            // apply_buff 块：非元素载荷 ⇒ 原引用（不重建）
            Assert.Same(plan.Payloads[1], rolled.Payloads[1]);

            // 中性：未抽 / 词表外 / 无元素载荷
            Assert.Same(plan, SkillVariantRules.ApplyRolledElement(plan, ""));
            Assert.Same(plan, SkillVariantRules.ApplyRolledElement(plan, "bogus_element"));
            Assert.Same(plan, SkillVariantRules.ApplyRolledElement(plan, null));
            SkillPrimitivePlan buffOnly = Compile(BuffOnlyDef());
            Assert.Same(buffOnly, SkillVariantRules.ApplyRolledElement(buffOnly, "fire"));
        }

        /// <summary>
        /// 用例 10（PayloadPlan 复制保真，规格 §7.3-3「禁改任何数值」）：反射逐字段比，
        /// 除 <c>DamageType</c> / <c>TypeRaw</c> 外必须全同。漏写一个字段 ⇒ 它被静默归零，只有本条能抓。
        /// </summary>
        [Fact]
        public void Payload_WithDamageType_CopyFidelity()
        {
            SkillPrimitivePlan plan = Compile(MixedDef());
            PayloadPlan src = plan.Payloads[0];
            PayloadPlan dst = src.WithDamageType(SkillDamageType.Poison, "poison");

            Assert.Equal(SkillDamageType.Poison, dst.DamageType);
            Assert.Equal("poison", dst.TypeRaw);

            FieldInfo[] fields = typeof(PayloadPlan).GetFields(BindingFlags.Public | BindingFlags.Instance);
            Assert.True(fields.Length >= 45, "PayloadPlan 字段数异常（" + fields.Length + "），本锁已失效");
            var changed = new List<string>();
            foreach (FieldInfo f in fields)
            {
                if (f.Name == "DamageType" || f.Name == "TypeRaw") continue;
                object a = f.GetValue(src);
                object b = f.GetValue(dst);
                if (!Equals(a, b)) changed.Add(f.Name + "(" + a + " != " + b + ")");
            }
            Assert.True(changed.Count == 0, "WithDamageType 复制漏字段/改了值：" + string.Join(", ", changed));
        }


        // ============================================================================================
        // ③ 源码锁
        // ============================================================================================

        /// <summary>
        /// 用例 13（随机源与字面量收敛，规格 §7.6-②③）：
        /// ① <c>UnityEngine.Random</c> 只在宿主 <c>SkillVariantRuntime</c> 出现，Core 规则文件 0 次；
        /// ② <c>random_variant</c> 字面量只在 JSON 读/写两处（SkillDefV3Json）+ 元数据一处（SkillDefV3 表）；
        ///    规则/运行时文件里 0 次（判据不许靠字符串键回查）。
        /// </summary>
        [Fact]
        public void SourceLock_RandomSourceAndKeyLiteralsConfined()
        {
            string rules = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillVariantRules.cs"));
            string runtime = SourceLockKit.StripComments(ReadSource("src", "SkillVariantRuntime.cs"));
            string json = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillDefV3Json.cs"));
            string def = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillDefV3.cs"));

            // ① 随机源单点
            Assert.DoesNotContain("UnityEngine.Random", rules);
            Assert.DoesNotContain("Random.value", rules);
            Assert.Equal(1, CountOccurrences(runtime, "UnityEngine.Random.value"));
            Assert.DoesNotContain("Random", SourceLockKit.StripComments(ReadSource("src", "Core", "SkillEagleEyeRules.cs")));

            // ② 键字面量收敛（def 里 2 处：TopLevelFieldNames 键序表 + FieldMeta 元数据）
            Assert.Equal(2, CountOccurrences(json, "\"random_variant\""));
            Assert.Equal(2, CountOccurrences(def, "\"random_variant\""));
            // 规则/宿主层不得用**键字面量**回查判据（诊断文案里提到键名是允许的，那不是查表）
            Assert.Equal(0, CountOccurrences(rules, "\"random_variant\""));
            Assert.Equal(0, CountOccurrences(runtime, "\"random_variant\""));

            // ③ 抽签入口唯一（宿主薄层只有一处调用规则层重建）
            Assert.Equal(1, CountOccurrences(runtime, "SkillVariantRules.ApplyRolledElement("));
            Assert.Equal(1, CountOccurrences(runtime, "SkillVariantRules.RollDamageType("));
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================

        private static SkillDefV3 BaseDef(string skillId, string variantGroup)
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W10",
                School = "强攻",
                Name = "随机元素测试技",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3,
                VariantGroup = variantGroup,
            };
        }

        private static SkillDefV3 DamageDef(string skillId, string variantGroup, string element, bool randomVariant)
        {
            SkillDefV3 def = BaseDef(skillId, variantGroup);
            def.RandomVariant = randomVariant;
            var dmg = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            dmg.Params["scale"] = "1";
            dmg.Params["type"] = element;
            def.Payloads.Add(dmg);
            return def;
        }

        /// <summary>damage（火）+ apply_buff 两块：验证「只换元素载荷、别的不动」。</summary>
        private static SkillDefV3 MixedDef()
        {
            SkillDefV3 def = BaseDef("CUST_RV_MIXED", "W10_X09");
            var dmg = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            dmg.Params["scale"] = "1.25";
            dmg.Params["type"] = "fire";
            def.Payloads.Add(dmg);
            var buff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            buff.Params["stat"] = "damage_pct";
            buff.Params["value"] = "12";
            buff.Params["duration"] = "6";
            def.Payloads.Add(buff);
            return def;
        }

        private static SkillDefV3 BuffOnlyDef()
        {
            SkillDefV3 def = BaseDef("CUST_RV_BUFFONLY", "W10_X10");
            var buff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            buff.Params["stat"] = "damage_pct";
            buff.Params["value"] = "12";
            buff.Params["duration"] = "6";
            def.Payloads.Add(buff);
            return def;
        }

        private static SkillPrimitivePlan Compile(SkillDefV3 def)
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), error);
            return plan;
        }

        private static int CountOccurrences(string text, string needle)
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

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
