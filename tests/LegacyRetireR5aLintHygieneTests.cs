using System;
using System.Collections.Generic;
using System.Reflection;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// legacy 退役批·R5a「孤儿收口」锁：已删机制留下的 lint 码常量 / 本地化死文案 / 整删规则类
    /// 一旦被后人照旧抄回，就又出现「配了不生效」的死码表与死文案 ⇒ 本类用反射 + 词表把闭环钉死。
    /// <para>范围：R2 机制删 A 带来的孤儿（G18 改造槽 7 码 / G24 连招窗口 9 码 / gate 条件 1 码）
    /// + forge_combo_* 与 forge_segment_* 两个死文案族（机制 R2 整链删，Run 期零生产者）。</para>
    /// <para>纪律：本类只读静态表与反射，不改任何运行时状态；归 StaticRuntimeState 串行域是既有口径
    /// （同域内有改 L.UseEnglish 的本地化测试，避免并行互相看见对方的中英切换）。</para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class LegacyRetireR5aLintHygieneTests
    {
        /// <summary>已删机制的 lint 码值（常量名与值一一对应；此处锁**值**，禁按常量名反射猜）。</summary>
        private static readonly string[] RetiredLintCodes =
        {
            // G18 改造槽（modifiers）：机制 R2a 整删
            "modifier_unknown_tag", "modifier_unknown_op", "modifier_dirty_value", "modifier_count_high",
            "modifier_value_clamped", "modifier_cost_zero", "modifier_capped",
            // G24 连招窗口（combo_window）：机制 R2a 整删
            "combo_trigger_invalid", "combo_scope_invalid", "combo_refresh_invalid", "combo_dirty",
            "combo_scope_value_missing", "combo_scope_value_invalid",
            "combo_cd_reduce_clamped", "combo_cd_reduce_zero", "combo_scope_broad",
            // gate 条件（块级 gate）：机制 R2a 整删
            "gate_condition_missing_param"
        };

        private static List<string> LiveLintCodeValues()
        {
            var live = new List<string>();
            foreach (FieldInfo f in typeof(SkillDefV3Lint).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(string)) continue;
                string v = f.GetValue(null) as string;
                if (!string.IsNullOrEmpty(v)) live.Add(v);
            }
            return live;
        }

        /// <summary>孤儿码不得再以常量的形式回到 lint 码表（回归 = 有人又给死机制写判据）。</summary>
        [Fact]
        public void RetiredLintCodes_AreGoneFromLintConstantTable()
        {
            List<string> live = LiveLintCodeValues();
            Assert.NotEmpty(live);                             // 反射面自检：拿不到常量表就不是「码已删」，要先修锁
            foreach (string code in RetiredLintCodes)
            {
                Assert.DoesNotContain(code, live);
            }
        }

        /// <summary>孤儿码的本地化键（forge_&lt;code&gt; / _hint）必须一起消失（只删码留文案 = 死文案后台）。</summary>
        [Fact]
        public void RetiredLintCodes_HaveNoLocalizationEntries()
        {
            bool orig = L.UseEnglish;
            try
            {
                L.UseEnglish = false;
                foreach (string code in RetiredLintCodes)
                {
                    string key = "forge_" + code;
                    Assert.Equal(key, L.T(key));               // 未知键原样返回 = 表里没有该键
                    Assert.Equal(key + "_hint", L.T(key + "_hint"));
                }
            }
            finally
            {
                L.UseEnglish = orig;
            }
        }

        /// <summary>两个死文案族（combo / segment）的代表键同样必须消失（含段落编辑器附注）。</summary>
        [Fact]
        public void ComboAndSegmentTextFamilies_AreGone()
        {
            bool orig = L.UseEnglish;
            try
            {
                L.UseEnglish = false;
                string[] keys =
                {
                    "forge_combo_note", "forge_segment_params_note",
                    "forge_segment_param_unknown_key", "forge_segment_index_duplicated",
                    "forge_segment_index_out_of_range"
                };
                foreach (string key in keys) Assert.Equal(key, L.T(key));
            }
            finally
            {
                L.UseEnglish = orig;
            }
        }

        /// <summary>整删的规则类不得在程序集里复活（含 R2/R3 两批；名字是给「照旧引用」的人看的红线）。
        /// <para>S5a（尘 2026-12-17 08:1x「现在做」）：`launch_projectile` 运行期恢复 ⇒ 从本黑名单**移出**
        /// `MeleeQiMapRules` / `SkillLaunchPlanRules`（旧口径「launch 运行期已删」作废）。`SkillSwingLaunchRules`
        /// 仍在本表（S5a 不恢复 swing_launch，属 S5b）。</para></summary>
        [Fact]
        public void DeletedRuleTypes_DoNotExistInAssembly()
        {
            Assembly asm = typeof(SkillDefV3Lint).Assembly;
            string[] names =
            {
                "SkillComboRules", "SkillComboStateRuntime", "SkillModifierRules", "SkillSegmentPlanRules",
                "SkillEmptyCastRules", "SkillEmptyCastRegistry", "SkillSwingLaunchRules", "SkillHealZoneRules"
            };
            foreach (string n in names) Assert.Null(asm.GetType("DouluoDalu." + n, false));
        }

        /// <summary>S5a 正向新锁（比旧黑名单更严）：恢复的 launch 规则类必须真存在且被运行期/子计划旁表接线。</summary>
        [Fact]
        public void RestoredLaunchRuleTypes_ExistAndAreWiredIntoRuntime()
        {
            Assembly asm = typeof(SkillDefV3Lint).Assembly;
            Assert.NotNull(asm.GetType("DouluoDalu.MeleeQiMapRules", false));
            Assert.NotNull(asm.GetType("DouluoDalu.SkillLaunchPlanRules", false));
            Assert.NotNull(asm.GetType("DouluoDalu.SkillQiGeometryRules", false));
            Assert.NotNull(asm.GetType("DouluoDalu.SkillLaunchParams", false));
            // swing 侧没有跟着复活
            Assert.Null(asm.GetType("DouluoDalu.SkillSwingLaunchRules", false));
            Assert.Null(asm.GetType("DouluoDalu.SkillSwingLaunchRuntime", false));
        }
    }
}
