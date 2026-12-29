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
    /// 机制补齐波 · 批 3 · S2 · P1-10：伤害转护盾（`apply_buff:stat=life_shield_pct`）+ 盾上限覆盖
    /// （`apply_buff:stat=shield_hp:shield_max_cap`）——5 例。
    ///
    /// 规格：mechanism-wave-batch3-spec.md R2 §3.4（T1-T5）/ §6 用例清单。
    /// 关键裁决（B2 降级）：`shield_max_cap` **只服务** `apply_buff:stat=shield_hp`；
    /// `life_shield_pct` 转换出的盾**不携带 cap**、恒吃 archetype 帽（`CurrentCaps`）。
    /// </summary>
    public sealed class SkillLifeShieldTests
    {
        // ============================================================================================
        // ① T1：伤害 × 转换率 = 盾量（纯函数单源）
        // ============================================================================================

        [Fact]
        public void LifeShield_ConvertsPercent()
        {
            Assert.Equal(30f, CombatPipeline.ComputeLifeShield(100f, 30f), 3);
            Assert.Equal(50f, CombatPipeline.ComputeLifeShield(250f, 20f), 3);
            // 转换率封顶 100%（MaxLifeShieldPct）：写 300% 只按 100% 算，防「一刀回满」
            Assert.Equal(100f, CombatPipeline.ComputeLifeShield(100f, 300f), 3);
            Assert.Equal(CombatPipeline.MaxLifeShieldPct, 100f, 3);
        }

        // ============================================================================================
        // ② T1：没有该增益 / 伤害为零 / 脏值 ⇒ 0（调用方短路，不建 0 量盾条目）
        // ============================================================================================

        [Fact]
        public void LifeShield_ZeroWhenNoBuff()
        {
            Assert.Equal(0f, CombatPipeline.ComputeLifeShield(100f, 0f), 3);      // 未挂 buff
            Assert.Equal(0f, CombatPipeline.ComputeLifeShield(100f, -20f), 3);    // 负值 = 关
            Assert.Equal(0f, CombatPipeline.ComputeLifeShield(0f, 30f), 3);       // 没造成伤害
            Assert.Equal(0f, CombatPipeline.ComputeLifeShield(-15f, 30f), 3);     // 脏伤害
            Assert.Equal(0f, CombatPipeline.ComputeLifeShield(float.NaN, 30f), 3);
            Assert.Equal(0f, CombatPipeline.ComputeLifeShield(100f, float.NaN), 3);

            // 词表侧：`life_shield_pct` 与 `lifesteal_pct` 是两个 stat（禁同键双义），双向解析
            StatusStat parsed;
            Assert.True(SkillBuffVocabulary.TryParse("life_shield_pct", out parsed));
            Assert.Equal(StatusStat.LifeShieldPct, parsed);
            Assert.Equal("life_shield_pct", SkillBuffVocabulary.ToWire(parsed));
            Assert.NotEqual(StatusStat.LifestealPct, parsed);
            // 无次数消费点（TriggerOf = None）⇒ 配 attack_charges 会被黄字 charges_without_consumer 提示
            Assert.False(SkillChargeRules.HasConsumer(StatusStat.LifeShieldPct));
        }

        // ============================================================================================
        // ③ T4：`shield_max_cap` = % 最大生命；值域 [1,500]；**只有** shield_hp 路径能用
        // ============================================================================================

        [Fact]
        public void ShieldCap_PercentOfMaxHp()
        {
            ShieldParams parsed;
            string error;
            Assert.True(ShieldParams.TryParse(Map(("shield_max_cap", "130")), out parsed, out error), error);
            Assert.True(parsed.HasShieldMaxCap);
            Assert.Equal(130f, parsed.EffectiveShieldMaxCapPct, 3);

            // 值域：0.5（会把盾砸成 0）与 501（超上限）都硬拒
            Assert.False(ShieldParams.TryParse(Map(("shield_max_cap", "0.5")), out parsed, out error));
            Assert.Contains("shield_max_cap", error);
            Assert.False(ShieldParams.TryParse(Map(("shield_max_cap", "501")), out parsed, out error));

            // 编译链：shield_hp 路径放行；非护盾产出路径（damage_pct / heal 无 overflow）硬拒
            SkillPrimitivePlan plan;
            string compileError;
            Assert.True(SkillPrimitivePlan.TryCompile(
                Row("apply_buff:stat=shield_hp,value=180,duration=8,shield_max_cap=130"), out plan, out compileError), compileError);
            Assert.False(SkillPrimitivePlan.TryCompile(
                Row("apply_buff:stat=damage_pct,value=10,duration=8,shield_max_cap=130"), out plan, out compileError));
            Assert.Contains("shield_max_cap", compileError);
            // 语法层同区间（与 ShieldParams 同常量）：501 在编译阶段就拒
            Assert.False(SkillPrimitivePlan.TryCompile(
                Row("apply_buff:stat=shield_hp,value=180,duration=8,shield_max_cap=501"), out plan, out compileError));
        }

        // ============================================================================================
        // ④ T5：不写 `shield_max_cap` ⇒ 走原本的 archetype 帽（逐字节旧行为）
        // ============================================================================================

        [Fact]
        public void ShieldCap_Absent_KeepsArchetypeCap()
        {
            ShieldParams parsed;
            string error;
            Assert.True(ShieldParams.TryParse(Map(), out parsed, out error), error);
            Assert.False(parsed.HasShieldMaxCap);
            Assert.Equal(0f, parsed.EffectiveShieldMaxCapPct, 3);   // 0 = 哨兵「不要覆盖」

            // 源码锁：DdBuffs.ApplyShield 只在 capPct > 0 时覆盖，否则回落 CurrentCaps 的 archetype 帽
            string buffs = ReadSource("src/DdBuffs.cs");
            Assert.Contains("if (capPct > 0f && !float.IsNaN(capPct))", buffs);
            Assert.Contains("float shieldMaxCap = caps.ShieldMaxCap;", buffs);
        }

        // ============================================================================================
        // ⑤ B2 降级行为锁：转换盾**不吃** `shield_max_cap`（防将来「看起来生效」）
        // ============================================================================================

        [Fact]
        public void LifeShield_IgnoresShieldMaxCap()
        {
            string patches = ReadSource("src/CombatPatches.cs");
            Assert.Equal(1, CountOf(patches, "\"dd:lifeshield\""));                 // 转换盾唯一来源键
            Assert.Equal(0, CountOf(patches, "EffectiveShieldMaxCapPct"));          // 转换行不传 cap

            // 唯一传 cap 的地方是 ExecuteApplyBuff → ApplySingleBuffEntry → ApplyShield（shield_hp 路径）
            string executor = ReadSource("src/SkillPayloadExecutor.cs");
            Assert.Equal(2, CountOf(executor, "shield.EffectiveShieldMaxCapPct"));  // 主/副两条属性各一次
            Assert.Equal(1, CountOf(executor, "shieldRefresh, shieldMaxCapPct)"));
            // 转换行的挂账调用（7 参、无 cap）必须存在且只有一处
            Assert.Contains("ShieldRefreshMode.Refresh);", patches);
            // executor 里两处挂账（shield_hp / 守护降级盾），只有 shield_hp 那处带 capPct。
            // R3a2：`overflow`（治疗过量转护盾）机制已删 ⇒ 原第三处挂账（heal 转盾）消失。
            Assert.Equal(2, CountOf(executor, "DdBuffs.ApplyShield("));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillParamMap Map(params (string Key, string Value)[] pairs)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in pairs) dict[kv.Key] = kv.Value;
            return SkillParamMap.FromDictionary(dict, "");
        }

        private static ActiveSkillRowV2 Row(string payloadRaw)
        {
            List<SkillPayloadSpec> payloads;
            string error;
            Assert.True(SkillParamSyntax.TryParsePayloadList(payloadRaw, out payloads, out error), error);

            var target = SkillParamMap.FromDictionary(
                new Dictionary<string, string>(StringComparer.Ordinal) { { "radius", "5" } }, "radius=5");
            return new ActiveSkillRowV2
            {
                SkillId = "CUST_S2_LIFE_SHIELD",
                WuhunId = "W08",
                Slot = 8,
                NameBase = "S2转盾",
                School = "敏攻",
                Targeting = SkillTargeting.Self,
                TargetParams = SkillParamMap.Empty,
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
