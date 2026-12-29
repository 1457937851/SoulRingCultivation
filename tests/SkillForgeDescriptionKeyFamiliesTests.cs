using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 描述批（夜间自主波 · 早上待尘拍板清单第 9 项）：C 波三族新机制的自动描述。
    //
    // 背景（cwave-data-build-report §5 挂账 W1）：`SkillForgeDescription` 的 DescribeBuff 只读
    // `stat/value/duration`、reactive_window 只读 `window` ⇒ `block_stun` / `on_lethal_*` / `blink_*`
    // 三族**永远不会进自动描述**；`StatLabel` 也没有 `death_ward` / `hit_immune` 分支 ⇒ W06_A09a 的
    // 面板上显示的是英文裸 wire（`death_ward +1`）。而 W18 a/b、W06_A09a 都是 `desc_auto=true`
    // ⇒ 玩家实际看不到「弹反眩晕 / 免死回血 / 受击闪烁」，也读不到中文。
    //
    // 本文件锁四件事（每组都带「回退」负控，防空转）：
    //   ① 三族句子在**该出现时必须出现**（含钳制后的数值，与运行时同一份单源）；
    //   ② 三族句子在**不该出现时不得出现**（键没写 / 词表写 none / stat 不是该族 ⇒ 句子消失）；
    //   ③ 属性标签回落控件词表后不得再出英文裸 wire（含未知属性原样回显的「不吞信息」口径）；
    //   ④ 随包内置库那 6 条定义的**真实产串**（端内玩家看到的就是这一串）+ 全库三族零裸 wire 的库级锁。
    // ============================================================================================
    public sealed class SkillForgeDescriptionKeyFamiliesTests
    {
        // ============================================================================================
        // ① block_stun：只属于 reactive_window（盾反眩晕）
        // ============================================================================================

        [Fact]
        public void Generate_ReactiveWindow_BlockStun_DescribesStunSeconds()
        {
            var def = ReactiveDef("10");
            def.DeliveryParams[SkillReactiveRules.BlockStunKey] = "1.5";

            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("反击窗口", desc);
            Assert.Contains("格挡弹反成功时眩晕攻击者 1.5 秒", desc);
            Assert.DoesNotContain(SkillReactiveRules.BlockStunKey, desc);   // 讲结果不讲实现
        }

        [Fact]
        public void Generate_ReactiveWindow_BlockStunOverCap_ShowsCappedSeconds()
        {
            // 黄 lint 已告知作者超顶；端内实际只晕 MaxBlockStunSeconds 秒 ⇒ 描述必须与端内同一个数，
            // 写「9 秒」就是当场说谎（判据单源 SkillReactiveRules.EffectiveBlockStunSeconds）。
            var def = ReactiveDef("10");
            def.DeliveryParams[SkillReactiveRules.BlockStunKey] = "9";

            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("眩晕攻击者 " + SkillParamSyntax.Fmt(SkillReactiveRules.MaxBlockStunSeconds) + " 秒", desc);
            Assert.DoesNotContain("9 秒", desc);
        }

        [Fact]
        public void Generate_ReactiveWindow_WithoutBlockStun_NoStunSentence()
        {
            // 回退负控：键没写 = 旧行为（弹反只踉跄+反击）⇒ 描述不得凭空多一句硬控
            string desc = SkillForgeDescription.Generate(ReactiveDef("4"));
            Assert.Contains("反击窗口", desc);
            Assert.DoesNotContain("眩晕", desc);
        }

        [Fact]
        public void Generate_ReactiveWindow_BlockStunZeroOrNegativeOrNaN_NoStunSentence()
        {
            // 运行时口径：0 / 负值 / 非数一律不施加眩晕（EffectiveBlockStunSeconds 返回 0）⇒ 描述句子同样消失
            foreach (string raw in new[] { "0", "-1", "abc" })
            {
                var def = ReactiveDef("4");
                def.DeliveryParams[SkillReactiveRules.BlockStunKey] = raw;
                string desc = SkillForgeDescription.Generate(def);
                Assert.DoesNotContain("眩晕", desc);
            }
        }

        [Fact]
        public void Generate_ReactiveWindow_NoWindow_KeepsLegacyPhrase()
        {
            // 零回归：没有 window/block_stun 的定义文案与改前逐字相同
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, Delivery = SkillDelivery.ReactiveWindow };
            Assert.Equal("进入反击窗口", SkillForgeDescription.Generate(def));
        }

        // ============================================================================================
        // ② on_lethal_*：只属于 apply_buff:stat=death_ward（免死触发三键）
        // ============================================================================================

        [Fact]
        public void Generate_Buff_DeathWard_OnLethal_DescribesHealCleanseCooldown()
        {
            var def = DeathWardDef("30", "all", "60", duration: "30");

            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("死亡守护", desc);                       // 中文标签（不是裸 wire）
            Assert.Contains("致死时回复 30% 生命", desc);
            Assert.Contains("清除全部负面状态", desc);
            Assert.Contains("该技能冷却 60 秒", desc);
            Assert.DoesNotContain("death_ward", desc);
            Assert.DoesNotContain(DeathWardSaveRules.OnLethalHealPctKey, desc);
            Assert.DoesNotContain(DeathWardSaveRules.OnLethalCleanseKey, desc);
            Assert.DoesNotContain(DeathWardSaveRules.OnLethalCooldownKey, desc);
        }

        [Fact]
        public void Generate_Buff_DeathWard_NoOnLethalKeys_NoSaveSentence()
        {
            // 回退负控：三键全缺省 ⇒ 运行时整段 inert（DeathWardSavePlan.HasAny=false）⇒ 描述不得加戏
            var def = DeathWardDef(null, null, null, duration: "30");
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("死亡守护", desc);
            Assert.DoesNotContain("致死时", desc);
        }

        [Fact]
        public void Generate_Buff_DeathWard_CleanseNone_NoCleanseSentence()
        {
            var def = DeathWardDef("20", "none", null, duration: null);
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("回复 20% 生命", desc);
            Assert.DoesNotContain("清除", desc);
        }

        [Fact]
        public void Generate_Buff_DeathWard_CleanseCustom_DescribesScope()
        {
            // 四词词表不是同义词：custom = 只清本模组自定义 SE；vanilla = 只清原版异常
            Assert.Contains("清除魂技负面状态",
                SkillForgeDescription.Generate(DeathWardDef(null, "custom", null, duration: null)));
            Assert.Contains("清除原版异常状态",
                SkillForgeDescription.Generate(DeathWardDef(null, "vanilla", null, duration: null)));
        }

        [Fact]
        public void Generate_Buff_DeathWard_HealOverCap_ShowsClampedHundred()
        {
            // 描述层不重算边界：同一份 ResolveSavePlan 把 250 钳成 100（否则「说回 250、端内只回满」）
            var def = DeathWardDef("250", null, null, duration: null);
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("回复 100% 生命", desc);
            Assert.DoesNotContain("250", desc);
        }

        [Fact]
        public void Generate_Buff_DeathWard_OnlyCooldown_StillSaysLethalTrigger()
        {
            // 只写冷却时句子仍要挂在「致死时」上，不能孤零零一句「该技能冷却 30 秒」（会被读成普通冷却）
            var def = DeathWardDef(null, null, "30", duration: null);
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("致死时该技能冷却 30 秒", desc);
        }

        // ============================================================================================
        // ③ blink_*：只属于 apply_buff:stat=hit_immune（受击闪烁）
        // ============================================================================================

        [Fact]
        public void Generate_Buff_HitImmune_NoKeys_StillDescribesDefaultBlink()
        {
            // **缺省不等于关**（BlinkOnHitRules 类注释 G2）：只要授了 hit_immune 就带闪烁，缺省 4 米 + 可穿怪。
            // 若描述按「键没写 = 不闪」处理，玩家会以为这层只是免伤 —— 事实相反。
            var def = HitImmuneDef(null, null, duration: "8");

            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("受击免疫", desc);                        // 中文标签（不是裸 wire）
            Assert.Contains("闪烁 " + SkillParamSyntax.Fmt(BlinkOnHitRules.DefaultBlinkDistanceMeters) + " 米", desc);
            Assert.Contains("可穿过敌人", desc);
            Assert.Contains("没有方向输入时朝远离攻击者的方向", desc);   // 方向回退链的玩家面说明
            Assert.Contains("空中/水里/船上只免疫不闪", desc);            // 闪烁门（G4）的真实边界
            Assert.DoesNotContain(BlinkOnHitRules.HitImmuneWireName, desc);
            Assert.DoesNotContain(BlinkOnHitRules.BlinkDistanceKey, desc);
            Assert.DoesNotContain(BlinkOnHitRules.BlinkPierceKey, desc);
        }

        [Fact]
        public void Generate_Buff_HitImmune_PierceOff_SaysStopAtEnemy()
        {
            string desc = SkillForgeDescription.Generate(HitImmuneDef("3", "0", duration: null));
            Assert.Contains("闪烁 3 米", desc);
            Assert.Contains("遇到敌人即停", desc);
            Assert.DoesNotContain("可穿过敌人", desc);
        }

        [Fact]
        public void Generate_Buff_HitImmune_CustomDistance_UsesValue()
        {
            string desc = SkillForgeDescription.Generate(HitImmuneDef("7.5", "1", duration: null));
            Assert.Contains("闪烁 7.5 米", desc);
            Assert.Contains("可穿过敌人", desc);
        }

        [Fact]
        public void Generate_Buff_NonHitImmune_NoBlinkSentence()
        {
            // 回退负控命门：判据是 **stat**，不是「键在不在」。语法层虽已硬拒「闪烁键写在别的 stat 上」，
            // 描述层也必须同口径 —— 否则一条手改 json 就能让「移动速度 +15%」后面挂一句闪烁。
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            payload.Params["stat"] = "move_speed_pct";
            payload.Params["value"] = "15";
            payload.Params[BlinkOnHitRules.BlinkDistanceKey] = "4";
            payload.Params[BlinkOnHitRules.BlinkPierceKey] = "1";
            def.Payloads.Add(payload);

            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("移动速度", desc);
            Assert.DoesNotContain("闪烁", desc);
        }

        [Fact]
        public void Generate_Buff_HitImmune_OutOfDomainDistance_NoBlinkSentence()
        {
            // 越界值语法层整条硬拒（定义根本编译不过）；描述层兜手改 json 时不猜数字，宁可不说
            string desc = SkillForgeDescription.Generate(HitImmuneDef("999", "1", duration: null));
            Assert.Contains("受击免疫", desc);
            Assert.DoesNotContain("闪烁", desc);
        }

        // ============================================================================================
        // ④ 属性标签回落控件词表（本批收益是整类：库内 36 条定义曾在这里漏成英文 wire）
        // ============================================================================================

        [Fact]
        public void Generate_Buff_StatNotInDescriptionSwitch_FallsBackToFieldLabel()
        {
            // 19 单记债兑现：描述 switch 落到 default 时回落到 SkillForgeFieldLabels.Stat（同一份词表）
            // B24：damage_taken_pct 标签从「受伤增幅」（说反了）改为运行期口径「减伤」
            Assert.Contains("减伤", BuffDesc("damage_taken_pct", "10"));
            Assert.DoesNotContain("受伤增幅", BuffDesc("damage_taken_pct", "10"));
            Assert.Contains("弹反", BuffDesc("parry", "1"));
            Assert.Contains("反击", BuffDesc("counter_attack", "20"));
            Assert.Contains("魂力消耗", BuffDesc("spirit_cost_pct", "-10"));
            Assert.DoesNotContain("damage_taken_pct", BuffDesc("damage_taken_pct", "10"));
        }

        [Fact]
        public void Generate_Buff_UnknownStat_EchoesWireWithoutSwallowing()
        {
            // 不吞信息：词表外的自定义属性名原样回显（与 FieldLabels.Stat 的 default 同口径）
            Assert.Contains("not_a_stat", BuffDesc("not_a_stat", "5"));
        }

        [Fact]
        public void Generate_Buff_EmptyStat_KeepsGenericLabel()
        {
            // 零回归：stat 缺失时旧文案是「增益」，回落 FieldLabels 后不得变成空串
            Assert.Contains("增益", BuffDesc("", "5"));
        }

        // ============================================================================================
        // ⑤ 控件词表：on_lethal_cleanse 四词（描述批补的最后一个 FieldLabels 缺口）
        // ============================================================================================

        [Fact]
        public void FieldLabel_OnLethalCleanseLabel_HasChineseForAllFourWords()
        {
            Assert.Equal("免死清负面", SkillForgeFieldLabels.ParamKey(DeathWardSaveRules.OnLethalCleanseKey));
            Assert.Equal("不清除", SkillForgeFieldLabels.ParamValue(DeathWardSaveRules.OnLethalCleanseKey, "none"));
            Assert.Equal("全部负面状态", SkillForgeFieldLabels.ParamValue(DeathWardSaveRules.OnLethalCleanseKey, "all"));
            Assert.Equal("魂技负面状态", SkillForgeFieldLabels.ParamValue(DeathWardSaveRules.OnLethalCleanseKey, "custom"));
            Assert.Equal("原版异常状态", SkillForgeFieldLabels.ParamValue(DeathWardSaveRules.OnLethalCleanseKey, "vanilla"));
            // 词表外：不崩、不吞信息（原样回显）
            Assert.Equal("bogus", SkillForgeFieldLabels.ParamValue(DeathWardSaveRules.OnLethalCleanseKey, "bogus"));
            // 大小写：**故意不宽容** —— 运行时 TryParseCleanse 只认小写四词（语法层同一道门），
            // 标签若在这里偷偷认了 `ALL`，编辑器就会向作者暗示一个端内根本不生效的写法。
            Assert.Equal(" ALL ", SkillForgeFieldLabels.ParamValue(DeathWardSaveRules.OnLethalCleanseKey, " ALL "));
            Assert.Equal(" NONE ", SkillForgeFieldLabels.ParamValue(DeathWardSaveRules.OnLethalCleanseKey, " NONE "));
        }

        // ============================================================================================
        // ⑥ 随包内置库：端内玩家真实看到的那 6 条产串（库级证据，不是合成定义）
        // ============================================================================================

        [Fact]
        public void ShippedLibrary_W18BlockStun_AppearsInAutoDescription()
        {
            // W18 a/b 是 desc_auto=true ⇒ 端内显示的就是这个生成串（display_desc 是死文本）
            foreach (string id in new[] { "W18_A01a", "W18_A01b" })
            {
                SkillDefV3 def = FindShipped(id);
                Assert.True(def.DescAuto, id + " 应当是 desc_auto=true（本用例的前提）");
                // 片 4a-2 搬库：`block_stun` 已由迁移改成一块 apply_debuff{stun}（迁移报告原文：
                //「block_stun 1.5 → 新增 apply_debuff{stun} 块」）⇒ 描述不再走 reactive 的 block_stun 句式，
                // 而是走效果块的「眩晕，持续 N 秒」句式。这里锁的是**新模型下的同一件事**（眩晕秒数可见）。
                Assert.False(def.DeliveryParams.ContainsKey(SkillReactiveRules.BlockStunKey),
                    "block_stun 已被迁移折算成 apply_debuff{stun} 块；若恢复原句式请改本锁");
                string desc = SkillForgeDescription.Generate(def);
                Assert.Contains("眩晕，持续 ", desc);
                Assert.Contains("进入反击窗口，持续 ", desc);
            }
        }

        [Fact]
        public void ShippedLibrary_W06DeathWard_AppearsInAutoDescription()
        {
            // W06_A09a 是 desc_auto=true：改动前这里是英文 `death_ward +1`，且完全没有回血/清负面/冷却
            SkillDefV3 def = FindShipped("W06_A09a");
            Assert.True(def.DescAuto, "W06_A09a 应当是 desc_auto=true（本用例的前提）");

            SkillDefPayloadV3 buff = FirstBuffPayload(def);
            Assert.NotNull(buff);
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("致死时回复 " + SkillParamSyntax.Fmt(ParseFloat(buff.Params, DeathWardSaveRules.OnLethalHealPctKey))
                + "% 生命", desc);
            Assert.Contains("清除全部负面状态", desc);
            Assert.Contains("该技能冷却 " + SkillParamSyntax.Fmt(ParseFloat(buff.Params, DeathWardSaveRules.OnLethalCooldownKey))
                + " 秒", desc);
            Assert.DoesNotContain("death_ward", desc);
        }

        [Fact]
        public void ShippedLibrary_AllDefinitions_AutoDescriptionHasNoRawWireOfThreeFamilies()
        {
            // 库级哨兵（cwave-data-build-report §5 W1 建议的那条锁，本批收窄到三族 = 本批范围）：
            // 任何定义的生成串都不得出现这三族的裸 wire 名 —— 一旦有人「加数据忘了加句」或「改了键名没同步描述」，
            // 这一条立刻见红，而不是等端内玩家看到英文。
            string[] forbiddenWires =
            {
                SkillReactiveRules.BlockStunKey,
                BlinkOnHitRules.BlinkDistanceKey,
                BlinkOnHitRules.BlinkPierceKey,
                BlinkOnHitRules.HitImmuneWireName,
                DeathWardSaveRules.OnLethalHealPctKey,
                DeathWardSaveRules.OnLethalCleanseKey,
                DeathWardSaveRules.OnLethalCooldownKey
            };

            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            Assert.True(defs.Count > 500, "内置库条数异常（应 >500，实际 " + defs.Count + "）");

            int autoCount = 0;
            foreach (SkillDefV3 def in defs)
            {
                if (def.DescAuto) autoCount++;
                string desc = SkillForgeDescription.Generate(def);
                for (int i = 0; i < forbiddenWires.Length; i++)
                {
                    Assert.False(desc.Contains(forbiddenWires[i]),
                        def.SkillId + " 的生成描述里出现了裸 wire「" + forbiddenWires[i] + "」：" + desc);
                }
            }
            // 负控（防空转）：库内确实有大量 desc_auto=true 的定义在被这条锁看着
            Assert.True(autoCount > 300, "desc_auto=true 的定义数异常（应 >300，实际 " + autoCount + "）");
        }

        // ============================================================================================
        // 测试夹具
        // ============================================================================================

        private static SkillDefV3 ReactiveDef(string window)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, Delivery = SkillDelivery.ReactiveWindow };
            if (window != null) def.DeliveryParams["window"] = window;
            return def;
        }

        private static SkillDefV3 DeathWardDef(string healPct, string cleanse, string cdSeconds, string duration)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            payload.Params["stat"] = "death_ward";
            payload.Params["value"] = "1";
            if (duration != null) payload.Params["duration"] = duration;
            if (healPct != null) payload.Params[DeathWardSaveRules.OnLethalHealPctKey] = healPct;
            if (cleanse != null) payload.Params[DeathWardSaveRules.OnLethalCleanseKey] = cleanse;
            if (cdSeconds != null) payload.Params[DeathWardSaveRules.OnLethalCooldownKey] = cdSeconds;
            def.Payloads.Add(payload);
            return def;
        }

        private static SkillDefV3 HitImmuneDef(string distance, string pierce, string duration)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            payload.Params["stat"] = BlinkOnHitRules.HitImmuneWireName;
            payload.Params["value"] = "1";
            if (duration != null) payload.Params["duration"] = duration;
            if (distance != null) payload.Params[BlinkOnHitRules.BlinkDistanceKey] = distance;
            if (pierce != null) payload.Params[BlinkOnHitRules.BlinkPierceKey] = pierce;
            def.Payloads.Add(payload);
            return def;
        }

        private static string BuffDesc(string stat, string value)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            payload.Params["stat"] = stat;
            payload.Params["value"] = value;
            def.Payloads.Add(payload);
            return SkillForgeDescription.Generate(def);
        }

        private static float ParseFloat(Dictionary<string, string> map, string key)
        {
            string raw;
            float v;
            if (map != null && map.TryGetValue(key, out raw) && SkillParamSyntax.TryParseNumber(raw, out v)) return v;
            return 0f;
        }

        private static SkillDefPayloadV3 FirstBuffPayload(SkillDefV3 def)
        {
            if (def == null || def.Payloads == null) return null;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                SkillDefPayloadV3 p = def.Payloads[i];
                if (p != null && p.Kind == SkillPayloadKind.ApplyBuff) return p;
            }
            return null;
        }

        private static SkillDefV3 FindShipped(string skillId)
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i] != null && defs[i].SkillId == skillId) return defs[i];
            }
            Assert.Fail("内置库里找不到定义 " + skillId);
            return null;
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库: " + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "随包内置技能库必须可整份载入，实际 status=" + result.Status + " error=" + result.Error);
            Assert.NotNull(result.Defs);
            return result.Defs;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
