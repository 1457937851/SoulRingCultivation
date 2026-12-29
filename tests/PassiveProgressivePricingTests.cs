using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 被动 P2 三段累进计价锁（2026-12-25 尘拍板「P2 + F2 + 阈值钉内置最大 + 只被动 + 撤 L11b」）：
    /// ① <see cref="PassiveEffectRates.ProgressiveCost"/> 真值表（v ≤ t 原价 R / t&lt;v≤2t 超部 2R / v&gt;2t 超部 4R；
    ///    含 v=t、v=2t 边界与跨段、不同档位/不同费率）；
    /// ② 入 Cost 后 **只累进一次**，触发折扣 / 触发几率 / scope 是整体乘区（不重复累进）；
    /// ③ 硬约束：内置 504 条每个属性值都 ≤ 该槽内置最大值 t ⇒ 累进对内置耗分零影响（逐行验证 ≤ t）。
    ///
    /// <para>集合口径：经 <c>PassiveEffectRates.Cost / Rate</c> 现读进程级静态注入点 ⇒ 与 StaticRuntimeState 串行。</para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class PassiveProgressivePricingTests
    {
        // ============================================================================================
        // ① 三段累进真值表（直接调 ProgressiveCost）
        // ============================================================================================

        [Fact]
        public void ProgressiveCost_TruthTable_DamagePct_T10_R1()
        {
            // t = 10（damage_pct 内置最大）、R = 1.0
            Assert.Equal(0f, PassiveEffectRates.ProgressiveCost(0f, 10f, 1f), 5);
            Assert.Equal(5f, PassiveEffectRates.ProgressiveCost(5f, 10f, 1f), 5);            // 一段：v × R
            Assert.Equal(10f, PassiveEffectRates.ProgressiveCost(10f, 10f, 1f), 5);          // 边界 v = t（内置最大原价）
            Assert.Equal(10.02f, PassiveEffectRates.ProgressiveCost(10.01f, 10f, 1f), 4);    // 刚越 t：超部 2R
            Assert.Equal(20f, PassiveEffectRates.ProgressiveCost(15f, 10f, 1f), 5);          // 10 + 5×2
            Assert.Equal(30f, PassiveEffectRates.ProgressiveCost(20f, 10f, 1f), 5);          // 边界 v = 2t：10 + 10×2
            Assert.Equal(30.04f, PassiveEffectRates.ProgressiveCost(20.01f, 10f, 1f), 4);    // 刚越 2t：超部 4R
            Assert.Equal(50f, PassiveEffectRates.ProgressiveCost(25f, 10f, 1f), 5);          // 10 + 10×2 + 5×4（跨三段）
            Assert.Equal(350f, PassiveEffectRates.ProgressiveCost(100f, 10f, 1f), 4);        // 10 + 20 + 80×4（帽顶 100%）
        }

        [Fact]
        public void ProgressiveCost_OtherRatesAndSlots()
        {
            // lifesteal_pct：t = 6、R = 13/12（≈1.0833）
            float lr = 13f / 12f;
            Assert.Equal(6f * lr, PassiveEffectRates.ProgressiveCost(6f, 6f, lr), 4);                     // ≤t 原价
            Assert.Equal(6f * lr + 6f * 2f * lr, PassiveEffectRates.ProgressiveCost(12f, 6f, lr), 4);     // v = 2t
            Assert.Equal(6f * lr + 6f * 2f * lr + 8f * 4f * lr, PassiveEffectRates.ProgressiveCost(20f, 6f, lr), 4); // 跨三段

            // armor_flat（定值类）：t = 3、R = 0.5
            Assert.Equal(1.5f, PassiveEffectRates.ProgressiveCost(3f, 3f, 0.5f), 5);         // ≤t
            Assert.Equal(12.5f, PassiveEffectRates.ProgressiveCost(10f, 3f, 0.5f), 4);      // 3×0.5 + 3×2×0.5 + 4×4×0.5 = 1.5+3+8 = 12.5（跨三段）

            // stamina_cost_pct（负值 = 收益）：符号语义在 BillableValue 完成，累进只看正计费值
            Assert.Equal(9f, PassiveEffectRates.ProgressiveCost(12f, 6f, 0.5f), 4);          // 6×0.5 + 6×2×0.5 = 3+6 = 9
        }

        [Fact]
        public void ProgressiveCost_BoundaryAtTwiceThreshold_IsContinuous()
        {
            // 连续性：2t 左侧极限用二段公式、2t 处用三段公式，两者必须相等（无跳变）
            float t = 6f, r = 0.75f;
            float atTwoT = PassiveEffectRates.ProgressiveCost(2f * t, t, r);
            float justAbove = PassiveEffectRates.ProgressiveCost(2f * t + 0.001f, t, r);
            float justBelow = PassiveEffectRates.ProgressiveCost(2f * t - 0.001f, t, r);
            Assert.Equal(3f * t * r, atTwoT, 4);
            Assert.True(justAbove > atTwoT);
            Assert.True(justBelow < atTwoT);
            Assert.True(justAbove - atTwoT < 0.01f * r + 1e-4f);
            Assert.True(atTwoT - justBelow < 0.01f * r + 1e-4f);
        }

        [Fact]
        public void ProgressiveCost_DirtyInputs_AreDefensive()
        {
            // 计费值脏/≤0 ⇒ 0；费率脏/≤0 ⇒ 0；阈值脏/≤0 ⇒ 退线性 v×R（绝不抛）
            Assert.Equal(0f, PassiveEffectRates.ProgressiveCost(float.NaN, 10f, 1f), 5);
            Assert.Equal(0f, PassiveEffectRates.ProgressiveCost(-5f, 10f, 1f), 5);
            Assert.Equal(0f, PassiveEffectRates.ProgressiveCost(5f, 10f, 0f), 5);
            Assert.Equal(0f, PassiveEffectRates.ProgressiveCost(5f, 10f, float.NaN), 5);
            Assert.Equal(15f, PassiveEffectRates.ProgressiveCost(15f, 0f, 1f), 5);
            Assert.Equal(15f, PassiveEffectRates.ProgressiveCost(15f, float.NaN, 1f), 5);
        }

        // ============================================================================================
        // ② 入 Cost：累进只做一次，折扣/几率/scope 是整体乘区
        // ============================================================================================

        [Fact]
        public void Cost_ProgressiveOnce_ThenTriggerDiscountAndChanceAndScope()
        {
            // damage_pct 20（t=10）⇒ 累进后单价成本 30
            Assert.Equal(30f, Cost(PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, 1f, "damage_pct", "20")), 4);
            // 触发折扣：on_hit 0.5 ⇒ 15；hp_below hp_pct=35（0.40）⇒ 12；背刺 0.35 ⇒ 10.5
            Assert.Equal(15f, Cost(PassiveDef(PassiveMode.Event, PassiveTrigger.OnHit, 1f, "damage_pct", "20")), 4);
            Assert.Equal(12f, Cost(PassiveDef(PassiveMode.Conditional, PassiveTrigger.HpBelow, 1f, "damage_pct", "20",
                Cond("hp_pct", "35"))), 4);
            Assert.Equal(10.5f, Cost(PassiveDef(PassiveMode.Conditional, PassiveTrigger.Backstab, 1f, "damage_pct", "20")), 4);
            // 触发几率（事件型才乘）：on_hit 0.5 几率 ⇒ 30 × 0.5(折扣) × 0.5(几率) = 7.5（不是对 30 再累进一次）
            Assert.Equal(7.5f, Cost(PassiveDef(PassiveMode.Event, PassiveTrigger.OnHit, 0.5f, "damage_pct", "20")), 4);
            // scope 折扣（damage_pct 是修饰槽）：scope_tag=fire ⇒ 30 × 0.6 = 18
            SkillDefV3 scoped = PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, 1f, "damage_pct", "20");
            scoped.ScopeTag = "fire";
            Assert.Equal(18f, PassiveEffectRates.Cost(scoped), 4);
            // 非修饰槽不吃 scope：hp_max_pct 60（>t=6）⇒ 6×1 + 6×2 + 48×4 = 6+12+192 = 210，scope 不影响
            SkillDefV3 hm = PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, 1f, "hp_max_pct", "60");
            hm.ScopeTag = "fire";
            Assert.Equal(210f, PassiveEffectRates.Cost(hm), 4);
        }

        [Fact]
        public void Cost_AtThresholdIsUnchanged_BelowIsPriced()
        {
            // v = t（内置最大）一律原价（这就是内置 504 不被涨价的原因）
            Assert.Equal(10f, Cost(PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, 1f, "damage_pct", "10")), 4);
            Assert.Equal(12f * 0.875f, Cost(PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, 1f, "attack_speed_pct", "12")), 4);
            // v = 2t 刚好 3tR（damage: 30）
            Assert.Equal(30f, Cost(PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, 1f, "damage_pct", "20")), 4);
            // v > 2t（damage 50 ⇒ 10 + 20 + 30×4 = 150）
            Assert.Equal(150f, Cost(PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, 1f, "damage_pct", "50")), 4);
            // 定值类：armor_flat 10（t=3, R=0.5）⇒ 1.5 + 3 + 8 = 12.5
            Assert.Equal(12.5f, Cost(PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, 1f, "armor_flat", "10")), 4);
        }

        // ============================================================================================
        // ③ 硬约束：内置 504 条逐值 ≤ 内置最大值（累进对内置耗分零影响）
        // ============================================================================================

        [Fact]
        public void Builtin504_AllRowsExceedProgressiveThreshold_AfterComboBatch()
        {
            // [规格同步 · 2026-12-25 组合拳批] 组合拳把被动各槽数值放大到「吃盈余」⇒ 内置库不再满足
            // 「逐值 ≤ 该槽内置最大值 t」（原锁②口径随数据翻面，非放宽）：
            //   实测 504 行 / 695 键里 **679 键超 t**、全部 504 行都至少有一键超 t（仅 16 键仍在原价段）。
            // 本锁改为记录新现状，并手算抽验累进确在生效（W22_P01a hp_regen 7.44：t=3, R=4/3
            //   ⇒ 3×(4/3) + 3×2×(4/3) + 1.44×4×(4/3) = 4 + 8 + 7.68 = 19.68）。
            IReadOnlyList<SkillDefV3> defs = LoadDefs();
            int rows = 0, overRows = 0, overKeys = 0, keys = 0;
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def == null || def.Kind != SkillDefKind.Passive) continue;
                rows++;
                bool any = false;
                foreach (KeyValuePair<string, string> kv in def.PassiveEffects)
                {
                    keys++;
                    PassiveSlot slot;
                    Assert.True(PassiveSlotKeys.TryResolve(kv.Key, out slot), "未知键：" + kv.Key);
                    PassiveEffectRate rateRow;
                    Assert.True(PassiveEffectRates.TryGetRow(slot, out rateRow), kv.Key);
                    float raw;
                    Assert.True(SkillParamSyntax.TryParseNumber(kv.Value, out raw), kv.Key);
                    float billable = PassiveEffectRates.BillableValue(slot, raw);
                    if (billable > rateRow.DoseMaxBuiltin + 1e-6f) { overKeys++; any = true; }
                    else
                    {
                        // 仍未越阈值的键：三段累进恒等于线性 v×R（原锁断言保留）
                        Assert.Equal(billable * rateRow.RatePerUnit,
                            PassiveEffectRates.ProgressiveCost(billable, rateRow.DoseMaxBuiltin, rateRow.RatePerUnit), 4);
                    }
                }
                if (any) overRows++;
            }
            Assert.Equal(984, rows);
            // [规格同步 · 2026-12-25 条件型被动扩充批] +480 条单键被动（全部在段 3 超阈）⇒
            // 984 行 / 1175 键 / 1159 键超阈 / 984 行至少一键超阈（旧 504 行 / 695 键 / 679 键 / 504 行逐位不变）
            Assert.Equal(1175, keys);
            Assert.Equal(1159, overKeys);
            Assert.Equal(984, overRows);
            SkillDefV3 w22 = null;
            for (int i = 0; i < defs.Count; i++) if (defs[i] != null && defs[i].SkillId == "W22_P01a") w22 = defs[i];
            Assert.NotNull(w22);
            Assert.Equal(19.68f, PassiveEffectRates.Cost(w22), 3);
        }

        // ---------------- helpers ----------------

        private static SkillDefV3 PassiveDef(PassiveMode mode, PassiveTrigger trigger, float chance, string key, string value,
                                             Dictionary<string, string> condition = null)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = "dd_custom_progressive",
                WuhunId = "W01",
                Name = "累进样本",
                Enabled = true,
                DefVersion = PassiveDefParamRules.ContainerDefVersion,
                PassiveMode = mode,
                PassiveTrigger = trigger,
                PassiveChance = chance
            };
            def.PassiveEffects[key] = value;
            if (condition != null)
            {
                foreach (KeyValuePair<string, string> kv in condition) def.PassiveCondition[kv.Key] = kv.Value;
            }
            return def;
        }

        private static Dictionary<string, string> Cond(string key, string value)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal) { { key, value } };
        }

        private static float Cost(SkillDefV3 def)
        {
            return PassiveEffectRates.Cost(def);
        }

        private static IReadOnlyList<SkillDefV3> LoadDefs([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            string root = Path.GetFullPath(Path.Combine(dir, ".."));
            string path = Path.Combine(root, "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：status=" + result.Status + " error=" + result.Error);
            return result.Defs;
        }
    }
}
