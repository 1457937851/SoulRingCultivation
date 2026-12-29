using System;
using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// C 波 · S2 · C1（免死金牌：触发载荷）xUnit 契约。
    ///
    /// 规格 = `E:/tools/dd-backlog/skill-rewrite/c-wave-spec.md` §1（R2 修订稿；关键裁决 B1 = 回血挂
    /// ApplyDamage Postfix、M6 = 四词清负面词表、M8 = 核销收口、m15/m16 = 新增分支 + 无 profile 即 inert）。
    ///
    /// <para><b>本文件覆盖</b>：① Core 纯规则（钳制/回血量/冷却门/词表）；② 键的三条登记链（全局白名单 +
    /// per-kind 放行 + 数值/符号分类）与中文标签；③ 语法层（per-kind 拒收、词表拒收、非数字拒收）；
    /// ④ 实体参数包与 JSON 往返；⑤ 两条 lint 码（红 `on_lethal_keys_without_death_ward` /
    /// 黄 `death_ward_without_lethal_keys`）。</para>
    ///
    /// <para><b>宿主面（回血插入点、反爆保留、核销收口）</b>在 <see cref="DeathWardSaveLockTests"/>：
    /// tests 只引用 Core，宿主的「顺序是命门」只能靠源码锁钉住（规格 §0.5 测试边界）。</para>
    ///
    /// <para>端内验收（开意志之盔 → 被一击打死 → 血回 X%、负面清空、技能进 CD、反爆照旧；非致命不触发；
    /// **专测 hp&gt;1 的常见路径**）归 W4 串行。</para>
    /// </summary>
    public sealed class DeathWardSaveRulesTests
    {
        // ============================================================================================
        // 一、键名与词表单源
        // ============================================================================================

        [Fact]
        public void Keys_AreExactlyTheSpecThree()
        {
            Assert.Equal("on_lethal_heal_pct", DeathWardSaveRules.OnLethalHealPctKey);
            Assert.Equal("on_lethal_cleanse", DeathWardSaveRules.OnLethalCleanseKey);
            Assert.Equal("on_lethal_cd_s", DeathWardSaveRules.OnLethalCooldownKey);
            // 三个键同族（lint 一条覆盖整族，规格 §0.3-4）
            Assert.All(new[]
            {
                DeathWardSaveRules.OnLethalHealPctKey,
                DeathWardSaveRules.OnLethalCleanseKey,
                DeathWardSaveRules.OnLethalCooldownKey
            }, k => Assert.StartsWith("on_lethal_", k, StringComparison.Ordinal));
        }

        /// <summary>
        /// M6：清负面词表 = `none` / `all` / `custom` / `vanilla`。
        /// **`none` 是键的词，不是枚举成员**（给 <see cref="SkillCleanseScope"/> 加 None 会改 `cleanse` 载荷的线上词表 =
        /// 换包边界）；`all/custom/vanilla` 三个词必须与 `cleanse:type=` 完全一致（真复用同一枚举）。
        /// </summary>
        [Fact]
        public void CleanseVocabulary_IsFourWords_AndTheThreeSharedOnesMatchCleanseType()
        {
            Assert.Equal(new[] { "none", "all", "custom", "vanilla" }, DeathWardSaveRules.CleanseNames.ToArray());
            Assert.DoesNotContain("none", SkillCleanseVocabulary.Names, StringComparer.Ordinal);

            // 三词与 cleanse:type= 的词表**逐字相等**（真复用，不是另抄一份）。
            // 片 4c-2：cleanse:type= 追加了 control / dot 两档（效果性质维度），但 on_lethal_cleanse 的线上词表
            // **刻意不动**（4 词是既定 wire，宽不宽是需求不是技术）；所以断言改成「开头三词逐字相同」而不是「整表相等」。
            var shared = DeathWardSaveRules.CleanseNames.Where(n => !string.Equals(n, "none", StringComparison.Ordinal)).ToArray();
            Assert.Equal(SkillCleanseVocabulary.Names.Take(shared.Length).ToArray(), shared);

            for (int i = 0; i < shared.Length; i++)
            {
                SkillCleanseScope scope;
                Assert.True(SkillCleanseVocabulary.TryParse(shared[i], out scope), shared[i]);
                bool hasCleanse;
                SkillCleanseScope wardScope;
                Assert.True(DeathWardSaveRules.TryParseCleanse(shared[i], out hasCleanse, out wardScope), shared[i]);
                Assert.True(hasCleanse, shared[i] + " 必须被认成「清」");
                Assert.Equal(scope, wardScope);
            }

            // 提示串覆盖四词（外放包/编辑器提示同一单源）
            Assert.Contains("none", DeathWardSaveRules.CleanseWireList);
            Assert.Contains("vanilla", DeathWardSaveRules.CleanseWireList);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("none")]
        [InlineData(" none ")]
        public void TryParseCleanse_EmptyOrNone_MeansNoCleanse(string raw)
        {
            bool hasCleanse;
            SkillCleanseScope scope;
            Assert.True(DeathWardSaveRules.TryParseCleanse(raw, out hasCleanse, out scope));
            Assert.False(hasCleanse);
        }

        [Theory]
        [InlineData("foo")]
        [InlineData("ALL")]
        [InlineData("0")]
        [InlineData("custom,vanilla")]
        public void TryParseCleanse_UnknownWord_IsRejected(string raw)
        {
            bool hasCleanse;
            SkillCleanseScope scope;
            Assert.False(DeathWardSaveRules.TryParseCleanse(raw, out hasCleanse, out scope),
                "'" + raw + "' 不是四词之一，必须返回 false（调用方才能硬拒，而不是静默当成「不清」）");
            Assert.False(hasCleanse);
        }

        // ============================================================================================
        // 二、计划折算（钳制边界 / HasAny）
        // ============================================================================================

        [Fact]
        public void ResolveSavePlan_NormalValues_AreKept()
        {
            DeathWardSavePlan plan = DeathWardSaveRules.ResolveSavePlan(35f, "custom", 25f);
            Assert.Equal(35f, plan.HealPct, 4);
            Assert.True(plan.HasCleanse);
            Assert.Equal(SkillCleanseScope.Custom, plan.CleanseScope);
            Assert.Equal(25f, plan.CooldownSeconds, 4);
            Assert.True(plan.HasAny);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(-10f)]
        [InlineData(-0.0001f)]
        public void ResolveSavePlan_NaNOrNegative_FallsBackToZero(float raw)
        {
            DeathWardSavePlan plan = DeathWardSaveRules.ResolveSavePlan(raw, null, raw);
            Assert.Equal(0f, plan.HealPct, 4);
            Assert.Equal(0f, plan.CooldownSeconds, 4);
            Assert.False(plan.HasAny, "NaN/负值回落 0 ⇒ 三键全 inert（不是「一个巨大的数」）");
        }

        [Fact]
        public void ResolveSavePlan_OverMax_IsClampedToTheSingleSourceConstants()
        {
            DeathWardSavePlan plan = DeathWardSaveRules.ResolveSavePlan(150f, null, 999f);
            Assert.Equal(DeathWardSaveRules.MaxHealPct, plan.HealPct, 4);
            Assert.Equal(DeathWardSaveRules.MaxCooldownSeconds, plan.CooldownSeconds, 4);
            Assert.Equal(100f, DeathWardSaveRules.MaxHealPct, 4);
            Assert.Equal(600f, DeathWardSaveRules.MaxCooldownSeconds, 4);
        }

        [Fact]
        public void HasAny_ReflectsEachKeyIndependently()
        {
            Assert.False(DeathWardSaveRules.ResolveSavePlan(0f, "none", 0f).HasAny);
            Assert.True(DeathWardSaveRules.ResolveSavePlan(1f, "none", 0f).HasAny);
            Assert.True(DeathWardSaveRules.ResolveSavePlan(0f, "all", 0f).HasAny);
            Assert.True(DeathWardSaveRules.ResolveSavePlan(0f, "none", 1f).HasAny);
            // 明确写 0 / none 与「不写」等价（G3 的主约束：三键全缺省 ⇒ 逐字节旧行为）
            Assert.Equal(DeathWardSavePlan.None.HasAny, DeathWardSaveRules.ResolveSavePlan(0f, "none", 0f).HasAny);
        }

        // ============================================================================================
        // 三、回血量与保命后血量（G1 的算术；B1 的插入点后果）
        // ============================================================================================

        [Theory]
        [InlineData(100f, 0f, 0f)]
        [InlineData(100f, 25f, 25f)]
        [InlineData(100f, 100f, 100f)]
        [InlineData(80f, 50f, 40f)]
        [InlineData(100f, 150f, 100f)]   // 超上限按 100% 算（钳制，不是回两倍）
        [InlineData(100f, -5f, 0f)]
        public void ComputeHealAmount_IsPercentageOfMaxHp(float maxHp, float pct, float expected)
        {
            Assert.Equal(expected, DeathWardSaveRules.ComputeHealAmount(maxHp, pct), 4);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-20f)]
        [InlineData(float.NaN)]
        public void ComputeHealAmount_NoUsableMaxHp_IsZero(float maxHp)
        {
            Assert.Equal(0f, DeathWardSaveRules.ComputeHealAmount(maxHp, 50f), 4);
        }

        [Fact]
        public void ComputeHealAmount_NaNOrZeroPct_IsZero()
        {
            Assert.Equal(0f, DeathWardSaveRules.ComputeHealAmount(100f, float.NaN), 4);
            Assert.Equal(0f, DeathWardSaveRules.ComputeHealAmount(100f, 0f), 4);
        }

        /// <summary>
        /// G1 的数字锁：原版结算完血恰为 1 ⇒ `1 + heal`。heal 30% of 100 = 30 ⇒ **31**。
        /// <para>与「受击前 hp 90 上算」区分开：90 + 30 触顶 = 100（差 69 点）。这正是规格 B1 说的
        /// 「挂在 Prefix 会算错」，本用例把这条偏差钉成数字，写错插入点的实现过不了它。</para>
        /// </summary>
        [Fact]
        public void ComputeSavedHealth_AfterSettlement_IsOnePlusHeal()
        {
            Assert.Equal(31f, DeathWardSaveRules.ComputeSavedHealth(1f, 30f, 100f), 4);
            Assert.Equal(100f, DeathWardSaveRules.ComputeSavedHealth(90f, 30f, 100f), 4);   // 反例：Prefix 口径
        }

        [Fact]
        public void ComputeSavedHealth_ClampsToMaxHp()
        {
            // 1 + 100（100% of 100）刚好触顶，不会溢出
            Assert.Equal(100f, DeathWardSaveRules.ComputeSavedHealth(1f, 99f, 100f), 4);
            Assert.Equal(100f, DeathWardSaveRules.ComputeSavedHealth(1f, 500f, 100f), 4);
            // 上限血未知（<=0）⇒ 不钳制，按加法给（原始数值单源，不当成「回 0」）
            Assert.Equal(31f, DeathWardSaveRules.ComputeSavedHealth(1f, 30f, 0f), 4);
        }

        [Fact]
        public void ComputeSavedHealth_ZeroOrNaNNHeal_KeepsHp()
        {
            Assert.Equal(1f, DeathWardSaveRules.ComputeSavedHealth(1f, 0f, 100f), 4);
            Assert.Equal(1f, DeathWardSaveRules.ComputeSavedHealth(1f, float.NaN, 100f), 4);
            Assert.Equal(0f, DeathWardSaveRules.ComputeSavedHealth(float.NaN, 0f, 100f), 4);
        }

        // ============================================================================================
        // 四、冷却写入门（G4）
        // ============================================================================================

        [Theory]
        [InlineData(30f, true, true)]
        [InlineData(30f, false, false)]   // G4：技能已不在已学列表 ⇒ 跳过写冷却
        [InlineData(0f, true, false)]     // 0 = 不另写
        [InlineData(-5f, true, false)]
        [InlineData(float.NaN, true, false)]
        public void ShouldWriteCooldown_OnlyWhenPositiveAndSkillFound(float cd, bool found, bool expected)
        {
            Assert.Equal(expected, DeathWardSaveRules.ShouldWriteCooldown(cd, found));
        }

        // ============================================================================================
        // 五、护印 stat 判定单源（宿主禁写 `stat == StatusStat.X` 字面量）
        // ============================================================================================

        [Fact]
        public void IsSaveTriggeringStat_IsOnlyDeathWard()
        {
            Assert.True(DeathWardSaveRules.IsSaveTriggeringStat(StatusStat.DeathWard));
            Assert.False(DeathWardSaveRules.IsSaveTriggeringStat(StatusStat.HitImmune));
            Assert.False(DeathWardSaveRules.IsSaveTriggeringStat(StatusStat.Parry));
            Assert.False(DeathWardSaveRules.IsSaveTriggeringStat(StatusStat.MoveSpeedPct));
            Assert.False(DeathWardSaveRules.IsSaveTriggeringStat(StatusStat.ShieldHP));
        }

        // ============================================================================================
        // 六、键的三条登记链 + 中文标签（规格 §1.3-2）
        // ============================================================================================

        [Fact]
        public void Keys_AreRegisteredInAllChains()
        {
            string[] keys =
            {
                DeathWardSaveRules.OnLethalHealPctKey,
                DeathWardSaveRules.OnLethalCleanseKey,
                DeathWardSaveRules.OnLethalCooldownKey
            };

            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                // 链① 全局白名单 + per-kind（只归 apply_buff）
                Assert.Contains(key, SkillParamRules.PayloadParamKeys);
                Assert.True(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.ApplyBuff, key), key);
                Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.Damage, key), key);
                Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.ApplyDebuff, key), key);
                // 链④ 编辑器中文标签（不得回落 wire，否则下拉框显英文）
                Assert.NotEqual(key, SkillForgeFieldLabels.ParamKey(key));
                // 链⑤ 值域提示（外放包 vocabulary.md 按本列生成；必须说清口径）
                Assert.NotEqual("数值", SkillForgeFieldLabels.ParamRangeHint(key));
            }

            // 链② 数值/符号分类：回血与冷却秒是数值键；清负面是四词词表键（不是数字）
            Assert.True(SkillParamRules.IsNumericParamKey(DeathWardSaveRules.OnLethalHealPctKey));
            Assert.True(SkillParamRules.IsNumericParamKey(DeathWardSaveRules.OnLethalCooldownKey));
            Assert.False(SkillParamRules.IsNumericParamKey(DeathWardSaveRules.OnLethalCleanseKey));
            // 链③ 0 是合法值 ⇒ 三个键都不进「正数」表（否则显式写 0 会被整条拒收）
            Assert.False(SkillParamRules.IsFlagParamKey(DeathWardSaveRules.OnLethalHealPctKey));
            Assert.False(SkillParamRules.IsFlagParamKey(DeathWardSaveRules.OnLethalCooldownKey));
            Assert.False(SkillParamRules.IsFlagParamKey(DeathWardSaveRules.OnLethalCleanseKey));
        }

        [Fact]
        public void RangeHints_CarryTheSingleSourceBoundaries()
        {
            Assert.Contains("100", SkillForgeFieldLabels.ParamRangeHint(DeathWardSaveRules.OnLethalHealPctKey));
            Assert.Contains("600", SkillForgeFieldLabels.ParamRangeHint(DeathWardSaveRules.OnLethalCooldownKey));
            string cleanseHint = SkillForgeFieldLabels.ParamRangeHint(DeathWardSaveRules.OnLethalCleanseKey);
            for (int i = 0; i < DeathWardSaveRules.CleanseNames.Count; i++)
            {
                Assert.Contains(DeathWardSaveRules.CleanseNames[i], cleanseHint);
            }
        }

        // ============================================================================================
        // 七、语法层（per-kind 拒收 / 词表硬拒 / 非数字硬拒）
        // ============================================================================================

        [Theory]
        [InlineData("apply_buff:stat=death_ward,value=1,on_lethal_heal_pct=30", true)]
        [InlineData("apply_buff:stat=death_ward,value=1,on_lethal_cleanse=all", true)]
        [InlineData("apply_buff:stat=death_ward,value=1,on_lethal_cleanse=none", true)]
        [InlineData("apply_buff:stat=death_ward,value=1,on_lethal_cd_s=20", true)]
        // 0 是合法值（= 不回血 / 不写冷却），必须能存
        [InlineData("apply_buff:stat=death_ward,value=1,on_lethal_heal_pct=0,on_lethal_cd_s=0", true)]
        // 三键可同时出现
        [InlineData("apply_buff:stat=death_ward,value=1,on_lethal_heal_pct=35,on_lethal_cleanse=custom,on_lethal_cd_s=45", true)]
        // 副属性是护印同样合法（同一块的 stat2 路径也登记；数据侧不强求）
        [InlineData("apply_buff:stat=move_speed_pct,value=10,stat2=death_ward,value2=1,on_lethal_cleanse=vanilla", true)]
        public void Syntax_OnLethalKeys_AcceptedOnApplyBuff(string payloadText, bool expectedOk)
        {
            List<SkillPayloadSpec> specs;
            string error;
            Assert.Equal(expectedOk, SkillParamRules.TryParsePayloads(payloadText, out specs, out error));
            if (!expectedOk) Assert.False(string.IsNullOrEmpty(error), "拒收必须给文案");
        }

        [Theory]
        // 拒：per-kind——只有 apply_buff 放行
        [InlineData("damage:on_lethal_heal_pct=30")]
        [InlineData("apply_debuff:stat=slow,on_lethal_heal_pct=30")]
        // 拒：词表不是四选一（静默落「不清」比拒收更坑）
        [InlineData("apply_buff:stat=death_ward,on_lethal_cleanse=foo")]
        [InlineData("apply_buff:stat=death_ward,on_lethal_cleanse=all,custom")]
        // 拒：数值键必须能解析成数字
        [InlineData("apply_buff:stat=death_ward,on_lethal_heal_pct=abc")]
        [InlineData("apply_buff:stat=death_ward,on_lethal_cd_s=abc")]
        public void Syntax_OnLethalKeys_RejectedWhenOutOfDomain(string payloadText)
        {
            List<SkillPayloadSpec> specs;
            string error;
            Assert.False(SkillParamRules.TryParsePayloads(payloadText, out specs, out error),
                "必须拒收：" + payloadText);
            Assert.False(string.IsNullOrEmpty(error));
        }

        /// <summary>
        /// 规格 §1.3-5 的分工：**写错 stat 不给语法层硬拒，给 lint 红**（与闪烁两键的硬拒口径不同）。
        /// 本用例把边界钉死：语法层放行（定义能存能跑），lint 红说清「那三键永远不会被读」。
        /// </summary>
        [Fact]
        public void Syntax_OnLethalKeysOnWrongStat_IsAcceptedButLintReds()
        {
            List<SkillPayloadSpec> specs;
            string error;
            Assert.True(SkillParamRules.TryParsePayloads(
                "apply_buff:stat=move_speed_pct,value=15,on_lethal_heal_pct=30", out specs, out error), error);

            Assert.False(specs[0].Params.IsEmpty);

            SkillDefV3 def = BuffDef("CUST_C1_WRONG_STAT");
            var buff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            buff.Params["stat"] = "move_speed_pct";
            buff.Params["value"] = "15";
            buff.Params[DeathWardSaveRules.OnLethalHealPctKey] = "30";
            def.Payloads.Add(buff);

            SkillDefLintIssue issue = SkillDefV3Lint.LintSingle(def).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.ROnLethalKeysWithoutDeathWard);
            Assert.NotNull(issue);
        }

        // ============================================================================================
        // 八、实体参数包 + JSON 往返
        // ============================================================================================

        [Fact]
        public void OnLethalParams_ParsesThreeKeys()
        {
            List<SkillPayloadSpec> specs;
            string error;
            Assert.True(SkillParamRules.TryParsePayloads(
                "apply_buff:stat=death_ward,value=1,on_lethal_heal_pct=35,on_lethal_cleanse=all,on_lethal_cd_s=20",
                out specs, out error), error);

            OnLethalParams parsed;
            Assert.True(OnLethalParams.TryParse(specs[0].Params, out parsed, out error), error);
            Assert.False(parsed.IsDefault);
            Assert.Equal(35f, parsed.Plan.HealPct, 4);
            Assert.True(parsed.Plan.HasCleanse);
            Assert.Equal(SkillCleanseScope.All, parsed.Plan.CleanseScope);
            Assert.Equal(20f, parsed.Plan.CooldownSeconds, 4);
            Assert.True(parsed.Plan.HasAny);

            // 包内缓存与单源解析一致（ExecuteApplyBuff 走缓存，不能是第二份口径）
            SkillEntityParamsBundle bundle = SkillEntityParamsCache.Get(specs[0].Params);
            Assert.Equal(parsed.Plan.HealPct, bundle.OnLethal.Plan.HealPct, 4);
            Assert.False(bundle.IsDefault);
        }

        [Fact]
        public void OnLethalParams_DefaultsToNone()
        {
            List<SkillPayloadSpec> specs;
            string error;
            Assert.True(SkillParamRules.TryParsePayloads(
                "apply_buff:stat=death_ward,value=1", out specs, out error), error);

            OnLethalParams parsed;
            Assert.True(OnLethalParams.TryParse(specs[0].Params, out parsed, out error), error);
            Assert.True(parsed.IsDefault);
            Assert.False(parsed.Plan.HasAny);
            Assert.False(parsed.Plan.HasCleanse);

            SkillEntityParamsBundle bundle = SkillEntityParamsCache.Get(specs[0].Params);
            Assert.True(bundle.OnLethal.IsDefault);

            // 空 map ⇒ 全缺省
            OnLethalParams empty;
            Assert.True(OnLethalParams.TryParse(null, out empty, out error));
            Assert.True(empty.IsDefault);
        }

        [Fact]
        public void OnLethalParams_ClampsOverMaxInsteadOfFailing()
        {
            // 语法层没有值域硬拒（规格 §1.3-1 明确「钳制」）⇒ 手改 json 写 500 也要能解析成 100
            List<SkillPayloadSpec> specs;
            string error;
            Assert.True(SkillParamRules.TryParsePayloads(
                "apply_buff:stat=death_ward,value=1,on_lethal_heal_pct=500,on_lethal_cd_s=9999", out specs, out error), error);

            OnLethalParams parsed;
            Assert.True(OnLethalParams.TryParse(specs[0].Params, out parsed, out error), error);
            Assert.Equal(DeathWardSaveRules.MaxHealPct, parsed.Plan.HealPct, 4);
            Assert.Equal(DeathWardSaveRules.MaxCooldownSeconds, parsed.Plan.CooldownSeconds, 4);
        }

        [Fact]
        public void OnLethalParams_RejectsBadTokensDirectly()
        {
            // 绕过语法层直构 map（编辑器/手改 json 的第二道门）
            OnLethalParams parsed;
            string error;
            Assert.False(OnLethalParams.TryParse(ParamMap(("on_lethal_heal_pct", "abc")), out parsed, out error));
            Assert.Contains(DeathWardSaveRules.OnLethalHealPctKey, error);

            Assert.False(OnLethalParams.TryParse(ParamMap(("on_lethal_cd_s", "abc")), out parsed, out error));
            Assert.Contains(DeathWardSaveRules.OnLethalCooldownKey, error);

            Assert.False(OnLethalParams.TryParse(ParamMap(("on_lethal_cleanse", "foo")), out parsed, out error));
            Assert.Contains("vanilla", error);   // 文案必须给合法词
        }

        [Fact]
        public void JsonRoundTrip_KeepsAllThreeKeys()
        {
            SkillDefV3 def = BuffDef("CUST_C1_JSON");
            def.Payloads.Add(new SkillDefPayloadV3
            {
                Kind = SkillPayloadKind.ApplyBuff,
                Params = Map(
                    ("stat", "death_ward"),
                    ("value", "1"),
                    ("on_lethal_heal_pct", "30"),
                    ("on_lethal_cleanse", "custom"),
                    ("on_lethal_cd_s", "15"))
            });

            string json = SkillDefV3Json.Serialize(def);
            Assert.Contains("on_lethal_heal_pct", json);
            Assert.Contains("on_lethal_cleanse", json);
            Assert.Contains("on_lethal_cd_s", json);

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);

            Dictionary<string, string> p = back.Payloads[0].Params;
            Assert.Equal("30", p["on_lethal_heal_pct"]);
            Assert.Equal("custom", p["on_lethal_cleanse"]);
            Assert.Equal("15", p["on_lethal_cd_s"]);
        }

        // ============================================================================================
        // 九、lint 两码（红：写错 stat；黄：护印无触发键）
        // ============================================================================================

        [Fact]
        public void Lint_WrongStat_IsRed_AndSaysTheKeysAreNeverRead()
        {
            SkillDefV3 def = BuffDef("CUST_C1_LINT_RED");
            AddBuff(def, "move_speed_pct", ("on_lethal_heal_pct", "30"));

            SkillDefLintIssue issue = SkillDefV3Lint.LintSingle(def).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.ROnLethalKeysWithoutDeathWard);

            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Equal("payloads[0].params", issue.Field);
            Assert.Contains("death_ward", issue.Suggestion);
            // 文案必须点出「只由护印落账那一条分支登记」——不是「弱一点」，是没有消费者
            Assert.Contains("护印", issue.Message);
        }

        [Fact]
        public void Lint_WrongStat_DoesNotFire_WhenStatOrStat2IsDeathWard()
        {
            SkillDefV3 stat = BuffDef("CUST_C1_LINT_OK1");
            AddBuff(stat, "death_ward", ("on_lethal_heal_pct", "30"));
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(stat).Issues,
                i => i.Code == SkillDefV3Lint.ROnLethalKeysWithoutDeathWard);

            SkillDefV3 stat2 = BuffDef("CUST_C1_LINT_OK2");
            var buff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            buff.Params["stat"] = "move_speed_pct";
            buff.Params["value"] = "10";
            buff.Params["stat2"] = "death_ward";
            buff.Params["value2"] = "1";
            buff.Params["on_lethal_cleanse"] = "all";
            stat2.Payloads.Add(buff);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(stat2).Issues,
                i => i.Code == SkillDefV3Lint.ROnLethalKeysWithoutDeathWard);
        }

        [Fact]
        public void Lint_DeathWardWithoutKeys_IsYellow_AndExplainsOldBehaviour()
        {
            // 库内 W11_A09a / W06_A09a 的现状就是这一档（数据批才补键）
            SkillDefV3 def = BuffDef("CUST_C1_LINT_Y");
            AddBuff(def, "death_ward", null);

            SkillDefLintIssue issue = SkillDefV3Lint.LintSingle(def).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.YDeathWardWithoutLethalKeys);

            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Equal("payloads[0].params", issue.Field);
            Assert.Contains("反爆", issue.Message);      // 说清「只有 1 血 + 反爆」
            Assert.Contains("on_lethal_heal_pct", issue.Suggestion);

            // 黄不是红：定义照样能存能跑（G3 的主约束）
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.ROnLethalKeysWithoutDeathWard);
        }

        [Fact]
        public void Lint_DeathWardWithAnyKey_HasNoYellow()
        {
            SkillDefV3 def = BuffDef("CUST_C1_LINT_Y_OK");
            AddBuff(def, "death_ward", ("on_lethal_cd_s", "20"));

            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YDeathWardWithoutLethalKeys);
        }

        [Fact]
        public void Lint_NeitherCode_FiresOnOtherPayloadKinds()
        {
            SkillDefV3 def = BuffDef("CUST_C1_LINT_OTHER");
            var dmg = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            dmg.Params["scale"] = "1";
            dmg.Params["on_lethal_heal_pct"] = "30";    // 只有 apply_buff 归这三键 ⇒ 本块不是本条码的靶面
            def.Payloads.Add(dmg);

            var issues = SkillDefV3Lint.LintSingle(def).Issues;
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.ROnLethalKeysWithoutDeathWard);
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.YDeathWardWithoutLethalKeys);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static SkillDefV3 BuffDef(string skillId)
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W11",
                School = "控制",
                Name = "免死金牌单测",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Enabled = true,
                DmgScale = 0f,
                DefVersion = 3
            };
        }

        private static void AddBuff(SkillDefV3 def, string statWire, params (string Key, string Value)[] extra)
        {
            var buff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            buff.Params["stat"] = statWire;
            buff.Params["value"] = "1";
            buff.Params["max_stacks"] = "1";
            if (extra != null)
            {
                for (int i = 0; i < extra.Length; i++) buff.Params[extra[i].Key] = extra[i].Value;
            }
            def.Payloads.Add(buff);
        }

        private static Dictionary<string, string> Map(params (string Key, string Value)[] pairs)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < pairs.Length; i++) map[pairs[i].Key] = pairs[i].Value;
            return map;
        }

        /// <summary>同一对键值的只读视图（<c>SkillParamMap</c> 是解析入口的形态，<c>Dictionary</c> 是定义存储的形态）。</summary>
        private static SkillParamMap ParamMap(params (string Key, string Value)[] pairs)
        {
            return SkillParamMap.FromDictionary(Map(pairs), "");
        }
    }
}
