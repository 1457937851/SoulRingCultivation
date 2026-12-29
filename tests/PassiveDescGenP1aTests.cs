using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 被动层描述生成器批 · P1a：甲案分派（Kind==Passive ⇒ GeneratePassive）+ link 壳空串（R1）+
    /// 36 键渲染（ParamKey 单源）+ 单位 public 单源（wire 串逐字不变）+ 上限提示（R4）。
    ///
    /// <para><b>本批只加生成器能力</b>：内置 504 行全部 <c>desc_auto=false</c> 手写，生成器对它们零影响
    /// （<see cref="SkillForgeDescription.Resolve"/> 仍走 DisplayDesc），故本文件同时是「0 数据改动」的行为锁。</para>
    /// <para>放 StaticRuntimeState 集合：被动预览串是本文件的一条逐字锁，locale 注入会让中英切换。</para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class PassiveDescGenP1aTests
    {
        // ---------------- 夹具 ----------------

        private static SkillDefV3 Passive(string id = "T_P01", string wuhun = "W01")
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = id,
                WuhunId = wuhun,
                Name = "测试被动",
                PassiveMode = PassiveMode.Permanent,
                PassiveTrigger = PassiveTrigger.None,
            };
        }

        private static PassiveSkillRowV2 Row(string skillId, string effects)
        {
            SkillParamMap map;
            string error;
            Assert.True(SkillParamRules.TryParseEffects(effects, out map, out error), "effects 非法：" + error);
            return new PassiveSkillRowV2
            {
                SkillId = skillId,
                WuhunId = "W01",
                Slot = 1,
                Mode = PassiveMode.Permanent,
                Trigger = PassiveTrigger.None,
                Effects = map,
            };
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static IReadOnlyList<SkillDefV3> LoadV4()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult r = SkillBaselineFile.Load(path);
            Assert.True(r.Ok, "v4 内置库载入失败：" + r.Status + " " + r.Error);
            return r.Defs;
        }

        // ============================================================================================
        // 1. 甲案分派：Kind==Passive ⇒ GeneratePassive
        // ============================================================================================

        // link 壳（R1）：passive_effects 为 null / 空 ⇒ 空串，判空按值覆盖所有来源（不特判 PassiveLink）。
        [Fact]
        public void Generate_PassiveLinkShell_EmptyEffects_ReturnsEmpty()
        {
            SkillDefV3 def = Passive();
            Assert.Equal("", SkillForgeDescription.Generate(def));

            def.PassiveEffects = null;
            Assert.Equal("", SkillForgeDescription.Generate(def));
        }

        // 被动即使被塞进主动载荷（数据模型允许、解析层拒收），也不许落进 15 个主动 payload 分支：
        // 分派必须在 Generate 顶部。effects 空时两种走法都出空串，故用载荷探针测「走没走主动路径」。
        [Fact]
        public void Generate_Passive_DoesNotRenderActivePayloadSegments()
        {
            SkillDefV3 def = Passive();
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1.5";
            def.Payloads[0].Params["type"] = "fire";

            string desc = SkillForgeDescription.Generate(def);
            Assert.Equal("", desc);
            Assert.DoesNotContain("1.5×", desc);
            Assert.DoesNotContain("火焰", desc);
        }

        // 主动面零改动：同一个 Generate 的主动路径照旧出载荷句（甲案只在顶部加一条分派）。
        [Fact]
        public void Generate_Active_StillRendersPayloadLine()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "T_A01", WuhunId = "W01" };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1.5";
            def.Payloads[0].Params["type"] = "fire";

            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("1.5×", desc);
            Assert.Contains("火焰", desc);
        }

        // Resolve / RefreshIfAuto 都只调 Generate ⇒ 被动自动继承，无需第二处改动（锁住这条继承关系）。
        [Fact]
        public void Resolve_Passive_FollowsDescAutoFlag()
        {
            SkillDefV3 def = Passive();
            def.DisplayDesc = "手写说明";
            def.DescAuto = false;
            Assert.Equal("手写说明", SkillForgeDescription.Resolve(def));

            def.DescAuto = true;
            Assert.Equal("", SkillForgeDescription.Resolve(def)); // link 壳 ⇒ 空串
        }

        // 已知边界（非本批引入）：link 壳手切成 auto ⇒ RefreshIfAuto 把手写说明覆写成空串。
        [Fact]
        public void RefreshIfAuto_PassiveLinkShell_OverwritesWithEmptyString()
        {
            SkillDefV3 def = Passive();
            def.DescAuto = true;
            def.DisplayDesc = "手写说明";
            Assert.True(SkillForgeDescription.RefreshIfAuto(def));
            Assert.Equal("", def.DisplayDesc);

            def.DescAuto = false;
            def.DisplayDesc = "手写说明";
            Assert.False(SkillForgeDescription.RefreshIfAuto(def));
            Assert.Equal("手写说明", def.DisplayDesc);
        }

        // ============================================================================================
        // 2. 36 键渲染：标签走 FieldLabels.ParamKey 单源，单位走 PassiveSlotKeys 单源
        // ============================================================================================

        // 36 键逐一渲染：label 来自 ParamKey（default 回落 Stat，hit_slow_pct 在 ParamKey 特判），
        // 单位来自 PassiveSlotKeys.UnitSuffixLabel；正值带「+」、末尾「。」；绝不漏成英文 wire。
        [Fact]
        public void GeneratePassive_All36EffectKeys_RenderLabelValueUnit()
        {
            IReadOnlyList<string> keys = SkillParamRules.EffectKeys;
            Assert.Equal(36, keys.Count);   // 白名单规模锁（改它会同时动 PassiveSlotKeys 的键→槽表）

            foreach (string wire in keys)
            {
                PassiveSlot slot;
                Assert.True(PassiveSlotKeys.TryResolve(wire, out slot), "槽位解析失败：" + wire);
                string label = SkillForgeFieldLabels.ParamKey(wire);
                Assert.NotEqual(wire, label);   // 36 键必须都有中文标签（含对敌槽 hit_slow_pct）

                // 对敌槽只在 on_hit 有引擎消费（P1b R6）：常驻列表一律不渲它，句式由 on_hit 用例单独锁。
                if (slot == PassiveSlot.HitSlowPct) continue;

                SkillDefV3 def = Passive();
                // 取 1：36 键里最小的写侧帽是 spirit_regen ±20（内置 max 2 × 10），1 对全键都合法
                // ⇒ 本用例只管「标签+值+单位」渲染，不该被写侧帽提示污染
                def.PassiveEffects[wire] = "1";
                string expected = "常驻效果：" + label + "+1" + PassiveSlotKeys.UnitSuffixLabel(slot)
                    + (slot == PassiveSlot.ShieldHp ? "（护盾持续 4 秒）" : "") + "。";   // 盾走独立 ApplyShield，时长单标
                string desc = SkillForgeDescription.Generate(def);
                Assert.Equal(expected, desc);
                Assert.DoesNotContain(wire, desc);
            }
        }

        // hit_slow_pct 的对敌槽：B17（2026-12-23 尘拍板「注意字段用中文显示」）之前**不在** FieldLabels.Stat 词表里
        // （恒回 wire），取词必须走 ParamKey 的显式特判；B17 起 Stat 也收录它（→「命中减速」，与 ParamKey 同词），
        // 原先「直调 Stat 会把英文 wire 甩给玩家」的缺口已闭合（选技层预览直接读 Stat）。
        // 本用例仍钉死：ParamKey/Stat 同词 + 被动描述走中文、不漏 wire。
        [Fact]
        public void GeneratePassive_HitSlow_UsesParamKeySpecialCase_NotStatFallback()
        {
            // B17 断言反转（原为 Assert.Equal("hit_slow_pct", Stat(...))：「Stat 不认识它」）：按新口径同步——
            // Stat 补收录后必须返回同一份中文，且与 ParamKey 逐字相同（两处不得漂移）。
            Assert.Equal("命中减速", SkillForgeFieldLabels.Stat("hit_slow_pct"));
            Assert.Equal("命中减速", SkillForgeFieldLabels.ParamKey("hit_slow_pct"));
            Assert.Equal(SkillForgeFieldLabels.ParamKey("hit_slow_pct"), SkillForgeFieldLabels.Stat("hit_slow_pct"));

            SkillDefV3 def = Passive();
            def.PassiveTrigger = PassiveTrigger.OnHit;
            def.PassiveMode = PassiveMode.Event;
            def.PassiveEffects["hit_slow_pct"] = "20";
            string desc = SkillForgeDescription.Generate(def);
            Assert.Equal("命中时触发：使目标移动速度-20%（持续 4 秒）。", desc);
            Assert.DoesNotContain("hit_slow_pct", desc);
        }

        // 负值原样（省耐 36 行全负）：不写「+」也不吞负号。
        [Fact]
        public void GeneratePassive_NegativeValueRendersAsIs()
        {
            SkillDefV3 def = Passive();
            def.PassiveEffects["stamina_cost_pct"] = "-4";
            Assert.Equal("常驻效果：体力消耗-4%。", SkillForgeDescription.Generate(def));
        }

        // 多项用「、」分项；顺序 = EffectKeys 白名单顺序（与字典插入序无关 ⇒ 同数据同串，确定性）。
        [Fact]
        public void GeneratePassive_MultipleItems_JoinedAndOrderedByWhitelist()
        {
            SkillDefV3 def = Passive();
            def.PassiveEffects["hp_max_pct"] = "5";
            def.PassiveEffects["damage_pct"] = "10";
            def.PassiveEffects["hp_regen"] = "2";
            Assert.Equal("常驻效果：伤害加成+10%、生命回复+2/秒、生命上限+5%。", SkillForgeDescription.Generate(def));
        }

        // 单位三分：7 个定值槽「点」、两个回复槽「/秒」、其余「%」。
        [Fact]
        public void GeneratePassive_UnitsFollowSlotKind()
        {
            SkillDefV3 def = Passive();
            // 3 行 ⇒ 键数系数 0.5：armor_flat 帽 3 / spirit_regen 帽 2 / carry_weight 帽 30（取帽内值，专测单位）
            def.PassiveEffects["armor_flat"] = "3";
            def.PassiveEffects["spirit_regen"] = "2";
            def.PassiveEffects["carry_weight"] = "15";
            Assert.Equal("常驻效果：护甲+3点、魂力回复+2/秒、负重+15点。", SkillForgeDescription.Generate(def));
        }

        // attack_pct 数据零行但**存量名锁**保留：走同一条渲染（与 damage_pct 同槽、可叠加）。
        [Fact]
        public void GeneratePassive_AttackPct_StillRenders()
        {
            SkillDefV3 def = Passive();
            def.PassiveEffects["attack_pct"] = "6";
            Assert.Equal("常驻效果：攻击加成+6%。", SkillForgeDescription.Generate(def));
        }

        // 0 值不是合法效果值（负值合法、0 非法），非数字同样不值得述：两者都不渲染，不造话。
        [Fact]
        public void GeneratePassive_ZeroOrNonNumericValues_RenderNothing()
        {
            SkillDefV3 def = Passive();
            def.PassiveEffects["damage_pct"] = "0";
            def.PassiveEffects["move_speed_pct"] = "abc";
            Assert.Equal("", SkillForgeDescription.Generate(def));
        }

        // ============================================================================================
        // 3. 上限提示（R4）：帽是全被动汇总后削的 ⇒ 只能提示「超出上限」，禁报帽值当最终值
        // ============================================================================================

        [Fact]
        public void GeneratePassive_ResistOverCap_AddsHint_ButNeverReportsCapAsFinalValue()
        {
            SkillDefV3 def = Passive();             // W01 普通武魂：抗性帽 60
            def.PassiveEffects["phys_res_pct"] = "80";
            string desc = SkillForgeDescription.Generate(def);
            Assert.Equal("常驻效果：物理抗性+80%（超出上限，实际以封顶为准）。", desc);
            Assert.DoesNotContain("60%", desc);     // 禁渲染「最终值 = 帽值」
        }

        [Fact]
        public void GeneratePassive_WriteCapOverflow_AddsHint_ForNonResistSlots()
        {
            // 写侧帽层（批 2 扩到 27 个其余槽）：单键 damage_pct 帽 100（2026-12-25 F2 百分比类）⇒ 105 超帽提示
            SkillDefV3 def = Passive();
            def.PassiveEffects["damage_pct"] = "105";
            Assert.Equal("常驻效果：伤害加成+105%（超出上限，实际以封顶为准）。", SkillForgeDescription.Generate(def));

            // 2 键 ⇒ 帽 ×0.6 = 60 ⇒ 65 超帽；同行的 hp_max_pct 5 在帽内不提示
            SkillDefV3 two = Passive();
            two.PassiveEffects["damage_pct"] = "65";
            two.PassiveEffects["hp_max_pct"] = "5";
            string d2 = SkillForgeDescription.Generate(two);
            Assert.Contains("伤害加成+65%（超出上限，实际以封顶为准）", d2);
            Assert.Contains("生命上限+5%", d2);
            Assert.DoesNotContain("生命上限+5%（超出上限", d2);
        }

        [Fact]
        public void GeneratePassive_TwoCapLayers_HintAppearsExactlyOnce()
        {
            // 两层同时命中（抗性槽既超运行期汇总帽又超写侧帽）⇒ 提示只出现一次（去重）
            SkillDefV3 def = Passive();
            def.PassiveEffects["fire_res_pct"] = "80";
            string desc = SkillForgeDescription.Generate(def);
            Assert.Equal("常驻效果：火焰抗性+80%（超出上限，实际以封顶为准）。", desc);
        }

        [Fact]
        public void GeneratePassive_ResistEqualCap_NoHint()
        {
            SkillDefV3 def = Passive();
            def.PassiveEffects["res_all_pct"] = "60";   // 等于帽不算超
            Assert.Equal("常驻效果：全抗性+60%。", SkillForgeDescription.Generate(def));
        }

        // 帽按武魂取 60/70（W11~W13 护甲 / W18 盾 +10），单源 PassiveEngineRules.ResolveResistCapPct。
        [Fact]
        public void GeneratePassive_ResistCapFollowsWuhunArchetype()
        {
            SkillDefV3 def = Passive(wuhun: "W18");   // 盾：帽 70
            def.PassiveEffects["fire_res_pct"] = "65";
            Assert.Equal("常驻效果：火焰抗性+65%。", SkillForgeDescription.Generate(def));

            def.PassiveEffects["fire_res_pct"] = "75";
            Assert.Equal("常驻效果：火焰抗性+75%（超出上限，实际以封顶为准）。", SkillForgeDescription.Generate(def));
        }

        [Fact]
        public void GeneratePassive_CooldownOverCap_AddsHint()
        {
            SkillDefV3 def = Passive();
            def.PassiveEffects["cooldown_pct"] = "50";   // 帽 50：等于帽不提示
            Assert.Equal("常驻效果：冷却缩减+50%。", SkillForgeDescription.Generate(def));

            def.PassiveEffects["cooldown_pct"] = "60";
            Assert.Equal("常驻效果：冷却缩减+60%（超出上限，实际以封顶为准）。", SkillForgeDescription.Generate(def));
        }

        // ============================================================================================
        // 4. 单位单源：wire 串逐字不变（两处现役 UI 预览的冻结契约）+ 中文映射同址第二函数
        // ============================================================================================

        [Fact]
        public void UnitSuffixWire_FrozenLiterals()
        {
            // 7 个定值槽空串
            Assert.Equal("", PassiveSlotKeys.UnitSuffixWire(PassiveSlot.SpiritMax));
            Assert.Equal("", PassiveSlotKeys.UnitSuffixWire(PassiveSlot.HpMaxFlat));
            Assert.Equal("", PassiveSlotKeys.UnitSuffixWire(PassiveSlot.ArmorFlat));
            Assert.Equal("", PassiveSlotKeys.UnitSuffixWire(PassiveSlot.BlockValue));
            Assert.Equal("", PassiveSlotKeys.UnitSuffixWire(PassiveSlot.ShieldHp));
            Assert.Equal("", PassiveSlotKeys.UnitSuffixWire(PassiveSlot.StaminaMax));
            Assert.Equal("", PassiveSlotKeys.UnitSuffixWire(PassiveSlot.CarryWeight));
            // 两个「每秒」槽
            Assert.Equal("/s", PassiveSlotKeys.UnitSuffixWire(PassiveSlot.HpRegen));
            Assert.Equal("/s", PassiveSlotKeys.UnitSuffixWire(PassiveSlot.SpiritRegen));
            // 其余全部「%」
            Assert.Equal("%", PassiveSlotKeys.UnitSuffixWire(PassiveSlot.DamagePct));
            Assert.Equal("%", PassiveSlotKeys.UnitSuffixWire(PassiveSlot.HitSlowPct));

            // 规模锁：7 空串 + 2 /s + 其余 %（改单位网格必须撞这里）
            int flat = 0, perSec = 0, pct = 0;
            for (int i = 0; i < PassiveSlotKeys.SlotCount; i++)
            {
                string wire = PassiveSlotKeys.UnitSuffixWire((PassiveSlot)i);
                if (wire.Length == 0) flat++;
                else if (wire == "/s") perSec++;
                else if (wire == "%") pct++;
                else Assert.Fail("未知单位串：" + wire);
            }
            Assert.Equal(7, flat);
            Assert.Equal(2, perSec);
            Assert.Equal(26, pct);
            Assert.Equal(35, PassiveSlotKeys.SlotCount);
        }

        // 中文映射第二个函数：只对 wire 串做映射（禁第二份槽位 switch）。
        [Fact]
        public void UnitSuffixLabel_ChineseMapping()
        {
            Assert.Equal("点", PassiveSlotKeys.UnitSuffixLabel(PassiveSlot.ArmorFlat));
            Assert.Equal("/秒", PassiveSlotKeys.UnitSuffixLabel(PassiveSlot.HpRegen));
            Assert.Equal("%", PassiveSlotKeys.UnitSuffixLabel(PassiveSlot.DamagePct));
        }

        // 现役 Core 侧 UI 预览逐字不变锁：抽 public 单源前后，预览串一字不动。
        [Fact]
        public void PassivePreviewText_VerbatimUnchanged_AfterUnitSourceExtraction()
        {
            var ctx = new PassiveContext
            {
                SoulId = "W01",
                ValueScale = 1f,
                TypeDiminish = 0.7f,
                AffixDiminish = 0.7f,
                ResistCapPct = 60f,
            };
            // 千年（×1.30）× 词缀衰减 0.7^(2-1) = 9.1
            Assert.Equal("伤害加成+9.1%", SkillTableRules.PassivePreviewText(Row("W01_P01", "damage_pct=10"), 1000f, 2, ctx));
            Assert.Equal("护甲+5.0", SkillTableRules.PassivePreviewText(Row("W01_P02", "armor_flat=5"), 10f, 1, ctx));
            Assert.Equal("魂力回复+2.0/s", SkillTableRules.PassivePreviewText(Row("W01_P03", "spirit_regen=2"), 10f, 1, ctx));
        }

        // ============================================================================================
        // 5. 0 数据改动锁：内置 504 被动全手写 ⇒ 生成器改动对它们零影响
        // ============================================================================================

        [Fact]
        public void BuiltinPassive504_ResolveStillReturnsHandwrittenDesc()
        {
            IReadOnlyList<SkillDefV3> defs = LoadV4();
            Assert.Equal(1562, defs.Count);

            int passives = 0, auto = 0;
            foreach (SkillDefV3 d in defs)
            {
                if (d.Kind != SkillDefKind.Passive) continue;
                passives++;
                if (d.DescAuto) auto++;
                Assert.True(d.DisplayDesc.Length > 10, "内置被动描述不该为空：" + d.SkillId);
                Assert.Equal(d.DisplayDesc, SkillForgeDescription.Resolve(d));
            }
            Assert.Equal(984, passives);
            Assert.Equal(0, auto);   // 全 false ⇒ Resolve 恒走 DisplayDesc（生成器对内置零影响）
        }
    }
}
