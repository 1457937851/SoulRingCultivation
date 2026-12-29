using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 可视化成长路线 · B24（2026-12-26 尘拍板）：「选技详情数值明细」的显示规则 = 工坊参数全集逐键归属
    //   尘口径：规则覆盖全部工坊参数，但技能真用了这个参数才显示（不按 v4 有没有人用筛；以后工坊新增参数要能同步）。
    //   全集单源 = ForgeFieldMetaTable（131 键；导出物 forge-schema.json 同数）；
    //   规则表   = GrowthDetailFieldRules（GrowthDetailFieldRule[]：键 → 显示（有值才出） / 不显示（原因码+人话））。
    //   锁面：
    //     ① 覆盖锁：ForgeFieldMetaTable.All 逐键必须在规则表有归属（显示项必须带 Emit、不显示项必须带原因）；
    //        + 变异：塞一个未登记新键 ⇒ FindUnregisteredKeys 必须报它（新增参数没登记 → 测试红）。
    //     ② 数据面锁：v4 全 1082 条逐条 —— 规则表 Shown 项对小票自己 Emit 出的每条都必须在详情文本里；
    //        逐键独立复核（不经规则表）：新补键有值即出、无值/缺省不出（含规模锚防扫描空转）。
    //     ③ 诚实锁：隐藏键的 wire 名不得泄漏进详情；tick_interval=1 不得出「每跳间隔」句。
    //     ④ 版式锁：详情栏 116 高（≈5.7 行）仍全装得下（最长仍 3 行 = SHARED_WARCRY；段② 单行不换行）。
    // ============================================================================================
    public sealed class GrowthDetailFieldRulesB24Tests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static SkillBaselineLoadResult LoadShippedV4()
        {
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json"));
            Assert.Equal(SkillBaselineLoadStatus.Loaded, loaded.Status);
            Assert.True(loaded.Defs != null && loaded.Defs.Count > 1000, "内置库条数异常");
            return loaded;
        }

        private static string F(float v)
        {
            return v.ToString("0.#", CultureInfo.InvariantCulture);
        }

        private static string Param(Dictionary<string, string> d, string key)
        {
            if (d == null) return "";
            string v;
            return d.TryGetValue(key, out v) && v != null ? v.Trim() : "";
        }

        private static float Num(Dictionary<string, string> d, string key)
        {
            float f;
            if (!float.TryParse(Param(d, key), NumberStyles.Float, CultureInfo.InvariantCulture, out f)) return 0f;
            return f;
        }

        private static List<SkillDefPayloadV3> AllPayloads(SkillDefV3 def)
        {
            var list = new List<SkillDefPayloadV3>();
            if (def.Payloads != null) list.AddRange(def.Payloads);
            if (def.Empower != null && def.Empower.AttackPayload != null) list.Add(def.Empower.AttackPayload);
            return list;
        }

        // ---------------- 1. 覆盖锁（关键）：全部工坊参数逐键有归属 ----------------

        [Fact]
        public void Coverage_EveryForgeFieldMetaKey_HasRule_AndShownOrHiddenWithReason()
        {
            // 全集单源锚（若工坊加参，这两行会先红：ForgeFieldMetaTableTests 管 132，本测管「新键必须有规则」）
            // 被动条件细化批（passive-condition-tiering）：include_self 登记为 Hide(Flag) ⇒ 131→132 / 70 显 + 62 隐 → 70 + 63
            Assert.Equal(132, ForgeFieldMetaTable.All.Count);
            Assert.Equal(132, GrowthDetailFieldRules.All.Count - 1);   // 132 工坊键 + 1 表外主旋钮 dmg_scale

            List<string> missing = GrowthDetailFieldRules.FindUnregisteredKeys(ForgeFieldMetaTable.All);
            Assert.True(missing.Count == 0,
                "以下工坊参数键未在 GrowthDetailFieldRules 登记（新增参数必须在规则表写「显示 或 不显示+原因」）："
                + string.Join("、", missing));

            int shown = 0, hidden = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < GrowthDetailFieldRules.All.Count; i++)
            {
                GrowthDetailFieldRule r = GrowthDetailFieldRules.All[i];
                Assert.True(seen.Add(r.Key), "规则键重复：" + r.Key);
                Assert.False(string.IsNullOrEmpty(r.Layer), "规则缺层名");
                Assert.False(string.IsNullOrEmpty(r.Field), "规则缺字段名");
                if (r.Shown)
                {
                    shown++;
                    Assert.NotNull(r.Emit);
                    Assert.Equal(GrowthDetailHideReason.None, r.HideReason);
                }
                else
                {
                    hidden++;
                    Assert.Null(r.Emit);
                    Assert.NotEqual(GrowthDetailHideReason.None, r.HideReason);
                    Assert.False(string.IsNullOrWhiteSpace(r.ReasonZh), "不显示项必须写原因：" + r.Key);
                }
            }
            Assert.Equal(70, shown);
            Assert.Equal(63, hidden);
            Assert.Equal(133, GrowthDetailFieldRules.All.Count);

            // 反向：规则键 ⊆ meta 键 ∪ {表外主旋钮 common.dmg_scale}（不得有野键/拼错键）
            var metaKeys = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < ForgeFieldMetaTable.All.Count; i++)
                metaKeys.Add(ForgeFieldMetaTable.All[i].Layer + "." + ForgeFieldMetaTable.All[i].Field);
            metaKeys.Add(GrowthDetailFieldRules.ExtraDmgScaleKey);
            for (int i = 0; i < GrowthDetailFieldRules.All.Count; i++)
            {
                GrowthDetailFieldRule r = GrowthDetailFieldRules.All[i];
                Assert.True(metaKeys.Contains(r.Key), "规则键不在工坊参数全集（也不是登记的表外键）：" + r.Key);
            }
            // 不显示原因码枚举全部用得上（没有变成死码）
            Assert.True(CountReason(GrowthDetailHideReason.ScaledSectionOne) > 0);
            Assert.True(CountReason(GrowthDetailHideReason.EnumChoice) > 0);
            Assert.True(CountReason(GrowthDetailHideReason.Flag) > 0);
            Assert.True(CountReason(GrowthDetailHideReason.MetaOrDesign) > 0);
            Assert.Equal(1, CountReason(GrowthDetailHideReason.RuntimeZero));   // effect.dash.return_window（v3 无载体）
        }

        private static int CountReason(GrowthDetailHideReason reason)
        {
            int n = 0;
            for (int i = 0; i < GrowthDetailFieldRules.All.Count; i++)
            {
                GrowthDetailFieldRule r = GrowthDetailFieldRules.All[i];
                if (!r.Shown && r.HideReason == reason) n++;
            }
            return n;
        }

        [Fact]
        public void Coverage_NewUnregisteredForgeParam_FailsLock()
        {
            // 变异：往工坊参数全集副本里塞一个未登记的新键 ⇒ 覆盖查询必须报它（= 新增参数没登记 ⇒ 测试红）
            var mutated = new List<ForgeFieldMeta>(ForgeFieldMetaTable.All);
            mutated.Add(new ForgeFieldMeta(ForgeFieldMetaTable.LayerTrigger, "__b24_new_param__", "新参数", ForgeControlKind.Number, "0"));
            List<string> missing = GrowthDetailFieldRules.FindUnregisteredKeys(mutated);
            Assert.Equal(new[] { "trigger.__b24_new_param__" }, missing);
            Assert.Null(GrowthDetailFieldRules.Find(ForgeFieldMetaTable.LayerTrigger, "__b24_new_param__"));

            // 未变异 ⇒ 空（扫描本身不是空转）
            Assert.Empty(GrowthDetailFieldRules.FindUnregisteredKeys(ForgeFieldMetaTable.All));
            Assert.NotNull(GrowthDetailFieldRules.Find(ForgeFieldMetaTable.LayerDeliveryZone, "follow_caster"));
        }

        // ---------------- 2. 数据面锁：v4 全 1082 条 ----------------

        [Fact]
        public void ShippedV4_AllShownRulesWithValue_AppearInDetailText()
        {
            SkillBaselineLoadResult loaded = LoadShippedV4();
            int rows = 0, emitted = 0;
            var bad = new List<string>();
            var fired = new HashSet<string>(StringComparer.Ordinal);
            foreach (SkillDefV3 def in loaded.Defs)
            {
                if (def == null) continue;
                rows++;
                string detail = GrowthRoutePreviewRules.BuildSlotDetailText(def, 764f, 423f);
                // 段② = 规则表直出（BuildDetailUnscaledItems 只是转调口）
                Assert.Equal(GrowthDetailFieldRules.BuildItems(def), GrowthRoutePreviewRules.BuildDetailUnscaledItems(def));

                for (int i = 0; i < GrowthDetailFieldRules.All.Count; i++)
                {
                    GrowthDetailFieldRule r = GrowthDetailFieldRules.All[i];
                    if (!r.Shown || r.Emit == null) continue;
                    List<string> texts = r.Emit(def);
                    if (texts == null) continue;
                    for (int j = 0; j < texts.Count; j++)
                    {
                        if (string.IsNullOrEmpty(texts[j])) continue;
                        fired.Add(r.Key);
                        emitted++;
                        if (!detail.Contains(texts[j], StringComparison.Ordinal))
                            bad.Add(def.SkillId + " 规则 " + r.Key + " 的文本未入详情：「" + texts[j] + "」");
                    }
                }
            }
            Assert.Equal(1562, rows);
            Assert.True(emitted > 2000, "段② 发行量异常（扫描可能空转）：" + emitted);
            // [规格同步 · 2026-12-25 组合拳批] 组合拳 Step1 把开关/领域 drain 全部清零 ⇒ 唯一由数据触发的
            // drain_hp_pct 规则（承载行 W05_A03a）不再发射 ⇒ 实触发规则数 55→54（其余 54 条不受影响）。
            Assert.True(fired.Count >= 54, "v4 实触发规则数异常：" + fired.Count);
            Assert.True(bad.Count == 0, string.Join("；", bad.GetRange(0, Math.Min(25, bad.Count))));
        }

        [Fact]
        public void ShippedV4_NewKeys_ShownWhenUsed_IndependentOfRuleTable()
        {
            // 逐键独立复核（不读 GrowthDetailFieldRules 表）：新补项「有值即出 / 缺省不出」+ 规模锚。
            SkillBaselineLoadResult loaded = LoadShippedV4();
            var bad = new List<string>();
            int drainSpiritRows = 0, drainHpRows = 0, followRows = 0, tickRows = 0, tickDefaultRows = 0;
            int dashSpeedRows = 0, intervalRows = 0, pierceRows = 0, fallRows = 0, spawnRows = 0, scaleRows = 0;
            int bounceRows = 0, bounceRadiusRows = 0, homingRows = 0, terrainRows = 0, triggerOnEnterRows = 0;
            int staggerRows = 0, knockbackRows = 0, blinkRows = 0, blinkPierceRows = 0, lethalRows = 0;
            int finisherRows = 0, cleanseRows = 0, healRatioRows = 0, passiveCondRows = 0;
            int allyRatioRows = 0, allyDurationRows = 0, redirectRatioRows = 0, redirectCountRows = 0;

            foreach (SkillDefV3 def in loaded.Defs)
            {
                if (def == null) continue;
                string detail = GrowthRoutePreviewRules.BuildSlotDetailText(def, 764f, 423f);
                Dictionary<string, string> dp = def.DeliveryParams ?? new Dictionary<string, string>(StringComparer.Ordinal);

                // ---- 领域：每秒扣三键 / 每跳间隔 / 跟随施法者 / 进入触发 ----
                if (def.Delivery == SkillDelivery.PersistentZone)
                {
                    float ds = Num(dp, "drain_spirit_pct");
                    if (ds > 0f)
                    {
                        drainSpiritRows++;
                        if (!detail.Contains("每秒扣魂力 " + F(ds) + "%", StringComparison.Ordinal))
                            bad.Add(def.SkillId + ": 缺每秒扣魂力 " + F(ds) + "%");
                    }
                    float dh = Num(dp, "drain_hp_pct");
                    if (dh > 0f)
                    {
                        drainHpRows++;
                        if (!detail.Contains("每秒扣生命 " + F(dh) + "%", StringComparison.Ordinal))
                            bad.Add(def.SkillId + ": 缺每秒扣生命 " + F(dh) + "%");
                    }
                    if (ZoneFollowRules.IsFollowOn(dp))
                    {
                        followRows++;
                        if (!detail.Contains("跟随施法者", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺跟随施法者");
                    }
                    if (Param(dp, "tick_interval").Length > 0)
                    {
                        float eff = SkillZoneTimingRules.ResolveTickInterval(Num(dp, "tick_interval"));
                        if (Math.Abs(eff - 1f) > 1e-4f)
                        {
                            tickRows++;
                            if (!detail.Contains("每跳间隔 " + F(eff) + " 秒", StringComparison.Ordinal))
                                bad.Add(def.SkillId + ": 缺每跳间隔 " + F(eff) + " 秒");
                        }
                        else
                        {
                            tickDefaultRows++;
                            if (detail.Contains("每跳间隔", StringComparison.Ordinal))
                                bad.Add(def.SkillId + ": tick_interval=1（缺省）不得出「每跳间隔」句");
                        }
                    }
                    if (Param(dp, "trigger_on_enter") == "1")
                    {
                        triggerOnEnterRows++;
                        if (!detail.Contains("进入触发", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺进入触发");
                    }
                }

                // ---- 位移：冲刺速度（无 speed = 瞬移 ⇒ 不出）----
                if (def.Delivery == SkillDelivery.DashMove)
                {
                    float speed = Num(dp, "speed");
                    if (speed > 0f)
                    {
                        dashSpeedRows++;
                        if (!detail.Contains("冲刺速度 " + F(speed), StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺冲刺速度");
                    }
                }

                // ---- 投射物：齐射间隔 / 穿透 / 天降 / 出生高度 / 模型放大 ----
                if (def.Delivery == SkillDelivery.Projectile)
                {
                    float interval = Num(dp, "interval");
                    if (interval > 0f)
                    {
                        intervalRows++;
                        if (!detail.Contains("齐射间隔 " + F(interval) + " 秒", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺齐射间隔");
                    }
                    if (Param(dp, "pierce") == "1")
                    {
                        pierceRows++;
                        if (!detail.Contains("穿透", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺穿透");
                    }
                    if (Param(dp, "fall") == "1")
                    {
                        fallRows++;
                        if (!detail.Contains("天降", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺天降");
                    }
                    float spawn = Num(dp, "spawn_height");
                    if (spawn > 0f)
                    {
                        spawnRows++;
                        if (!detail.Contains("出生高度 " + F(spawn) + " 米", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺出生高度");
                    }
                    float ws = SkillProjectileExtras.ResolveWeaponScale(Num(dp, "weapon_scale"));
                    if (Num(dp, "weapon_scale") > 0f && Math.Abs(ws - 1f) > 1e-4f)
                    {
                        scaleRows++;
                        if (!detail.Contains("模型放大 " + ws.ToString("0.##", CultureInfo.InvariantCulture) + " 倍", StringComparison.Ordinal))
                            bad.Add(def.SkillId + ": 缺模型放大");
                    }
                }

                // ---- 赋能：弹射次数 / 弹射半径 / 对岩石矿石倍率 / 追踪转向 ----
                if (def.Delivery == SkillDelivery.Empower && def.Empower != null)
                {
                    SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(def.Empower);
                    if (spec.Enabled)
                    {
                        if (spec.BounceCount > 0)
                        {
                            bounceRows++;
                            if (!detail.Contains("弹射 " + spec.BounceCount.ToString(CultureInfo.InvariantCulture) + " 次", StringComparison.Ordinal))
                                bad.Add(def.SkillId + ": 缺弹射次数");
                        }
                        if (spec.BounceRadius > 0f)
                        {
                            bounceRadiusRows++;
                            if (!detail.Contains("弹射半径 " + F(spec.BounceRadius) + " 米", StringComparison.Ordinal))
                                bad.Add(def.SkillId + ": 缺弹射半径");
                        }
                        if (spec.Homing > 0f)
                        {
                            homingRows++;
                            if (!detail.Contains("追踪转向 " + spec.Homing.ToString("0.##", CultureInfo.InvariantCulture) + "°/秒", StringComparison.Ordinal))
                                bad.Add(def.SkillId + ": 缺追踪转向");
                        }
                        if (spec.TerrainMult > 1f)
                        {
                            terrainRows++;
                            if (!detail.Contains("对岩石/矿石伤害 ×" + spec.TerrainMult.ToString("0.##", CultureInfo.InvariantCulture), StringComparison.Ordinal))
                                bad.Add(def.SkillId + ": 缺对岩石/矿石伤害");
                        }
                    }
                }

                // ---- 效果块：削韧 / 击退 / 闪烁 / 免死 / 治疗额外百分比 / 净化上限 / 分摊 / 重定向 ----
                foreach (SkillDefPayloadV3 p in AllPayloads(def))
                {
                    if (p == null || p.Params == null) continue;
                    if (p.Kind == SkillPayloadKind.Damage)
                    {
                        float st = Num(p.Params, "stagger");
                        if (st > 1f)
                        {
                            staggerRows++;
                            if (!detail.Contains("削韧 ×" + st.ToString("0.##", CultureInfo.InvariantCulture), StringComparison.Ordinal))
                                bad.Add(def.SkillId + ": 缺削韧 ×");
                        }
                        float kb = Num(p.Params, "knockback");
                        if (kb > 0f)
                        {
                            knockbackRows++;
                            if (!detail.Contains("击退 ×" + kb.ToString("0.##", CultureInfo.InvariantCulture), StringComparison.Ordinal))
                                bad.Add(def.SkillId + ": 缺击退 ×");
                        }
                    }
                    if (p.Kind == SkillPayloadKind.ApplyBuff && Param(p.Params, "stat") == "hit_immune")
                    {
                        float bd = Num(p.Params, BlinkOnHitRules.BlinkDistanceKey);
                        if (bd > 0f)
                        {
                            blinkRows++;
                            if (!detail.Contains("闪烁距离 " + F(bd) + " 米", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺闪烁距离");
                        }
                        if (Param(p.Params, BlinkOnHitRules.BlinkPierceKey) == "1")
                        {
                            blinkPierceRows++;
                            if (!detail.Contains("闪烁穿怪", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺闪烁穿怪");
                        }
                    }
                    if (p.Kind == SkillPayloadKind.ApplyBuff && Param(p.Params, "stat") == "death_ward")
                    {
                        if (Num(p.Params, DeathWardSaveRules.OnLethalHealPctKey) > 0f || Num(p.Params, DeathWardSaveRules.OnLethalCooldownKey) > 0f)
                        {
                            lethalRows++;
                            if (!detail.Contains("免死", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺免死触发项");
                        }
                    }
                    if (p.Kind == SkillPayloadKind.HealResource && Num(p.Params, "ratio") > 0f)
                    {
                        healRatioRows++;
                        if (!detail.Contains("额外百分比", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺额外百分比");
                    }
                    if (p.Kind == SkillPayloadKind.Cleanse && Num(p.Params, "count") > 0f)
                    {
                        cleanseRows++;
                        if (!detail.Contains("最多清", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺最多清 N 个");
                    }
                    if (p.Kind == SkillPayloadKind.AllyDamageShare && Num(p.Params, "ratio") > 0f)
                    {
                        allyRatioRows++;
                        if (!detail.Contains("分担比例", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺分担比例");
                        if (Num(p.Params, "duration") > 0f) allyDurationRows++;
                    }
                    if (p.Kind == SkillPayloadKind.DamageRedirect && Num(p.Params, "ratio") > 0f)
                    {
                        redirectRatioRows++;
                        if (!detail.Contains("转移比例", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺转移比例");
                        if (Num(p.Params, "count") > 0f)
                        {
                            redirectCountRows++;
                            if (!detail.Contains("最多转给", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺最多转给 N 个");
                        }
                    }
                }

                // ---- 处决窗口 / 被动血量条件 ----
                if (def.FinisherWindow != null && def.FinisherWindow.Enabled)
                {
                    finisherRows++;
                    if (!detail.Contains("处决线", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺处决线");
                    if (def.FinisherWindow.Execute && !detail.Contains("即死", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺即死");
                }
                else if (detail.Contains("处决线", StringComparison.Ordinal))
                {
                    bad.Add(def.SkillId + ": 没开处决窗口却出现「处决线」");
                }
                if (Num(def.PassiveCondition, "hp_pct") > 0f)
                {
                    passiveCondRows++;
                    if (!detail.Contains("生命低于 ", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺生命低于 N%");
                }
            }

            Assert.True(bad.Count == 0, string.Join("；", bad.GetRange(0, Math.Min(25, bad.Count))));

            // 规模锚（v4 实读；防扫描空转）
            // [规格同步 · 2026-12-26 恢复持续扣魂] 恢复 41 条 drain ⇒ 42 条 drain_spirit + 1 条 drain_hp（W05_A03a）
            Assert.Equal(42, drainSpiritRows);
            Assert.Equal(1, drainHpRows);
            Assert.Equal(12, followRows);
            Assert.Equal(1, tickRows);
            Assert.Equal(57, tickDefaultRows);
            Assert.Equal(1, triggerOnEnterRows);
            Assert.Equal(9, dashSpeedRows);
            Assert.Equal(2, intervalRows);
            Assert.Equal(1, pierceRows);
            Assert.Equal(9, fallRows);
            Assert.Equal(9, spawnRows);
            Assert.Equal(8, scaleRows);
            Assert.Equal(1, bounceRows);
            Assert.Equal(1, bounceRadiusRows);
            Assert.Equal(1, homingRows);
            Assert.Equal(2, terrainRows);
            Assert.Equal(7, staggerRows);
            Assert.Equal(1, knockbackRows);
            Assert.Equal(2, blinkRows);
            Assert.Equal(2, blinkPierceRows);
            Assert.Equal(2, lethalRows);
            Assert.Equal(3, finisherRows);
            Assert.Equal(2, cleanseRows);
            Assert.Equal(1, healRatioRows);
            Assert.Equal(56, passiveCondRows);   // [2026-12-25 条件型被动扩充批] 4 → 56（新增 52 条 hp_below 带 hp_pct）
            Assert.Equal(3, allyRatioRows);
            Assert.Equal(2, allyDurationRows);
            Assert.Equal(2, redirectRatioRows);
            Assert.Equal(2, redirectCountRows);
        }

        [Fact]
        public void ShippedV4_HiddenKeys_DoNotLeakWireTokens()
        {
            // 不显示项的 wire 名 / 内部标记不得泄漏进详情（「不显示」= 真不显示，不是换个地方漏）
            string[] banned =
            {
                "toggle_origin", "return_window", "guide_orbit", "orbit_facing", "shape_kind",
                "map_point", "line_of_sight", "creature_filter", "sort_by", "targeting_phase",
                "over_range", "include_players", "move_policy", "release_mode", "hit_timing",
                "window_type", "trigger_point", "drain_resource", "boost_total", "dmg_scale",
                "screen", "drain_stamina_pct"
            };
            SkillBaselineLoadResult loaded = LoadShippedV4();
            var bad = new List<string>();
            foreach (SkillDefV3 def in loaded.Defs)
            {
                if (def == null) continue;
                string detail = GrowthRoutePreviewRules.BuildSlotDetailText(def, 764f, 423f);
                for (int i = 0; i < banned.Length; i++)
                {
                    if (detail.Contains(banned[i], StringComparison.Ordinal))
                        bad.Add(def.SkillId + ": 详情泄漏隐藏键 wire「" + banned[i] + "」");
                }
            }
            Assert.True(bad.Count == 0, string.Join("；", bad.GetRange(0, Math.Min(20, bad.Count))));
        }

        // ---------------- 3. 版式锁：详情栏 116 高仍装得下 ----------------

        [Fact]
        public void ShippedV4_DetailLayout_StillFitsDetailBar116_Max3Lines()
        {
            // 估算口径与 B20 一致：944 宽 / 11px ⇒ 单行 ≈ 85.8 字（CJK 计 1 字）；详情栏 116 高 → 正文可视 82 canvas ≈ 5.7 行。
            const float charsPerLine = 85.8f;
            SkillBaselineLoadResult loaded = LoadShippedV4();
            int maxLines = 0;
            var maxIds = new List<string>();
            int maxLen = 0;
            var bad = new List<string>();
            var hist = new Dictionary<int, int>();
            foreach (SkillDefV3 def in loaded.Defs)
            {
                if (def == null) continue;
                string detail = GrowthRoutePreviewRules.BuildSlotDetailText(def, 764f, 423f);
                Assert.False(string.IsNullOrEmpty(detail), def.SkillId + ": 详情为空");
                string[] parts = detail.Split('\n');
                // 段②（第二段）单行不换行：新项没把第二行顶穿（实测最长 80 字 < 85.8）
                if (parts.Length == 2 && parts[1].Length > 85)
                    bad.Add(def.SkillId + ": 段② 行过长（会换行）" + parts[1].Length);
                int est = 0;
                for (int i = 0; i < parts.Length; i++)
                    est += Math.Max(1, (int)Math.Ceiling(parts[i].Length / charsPerLine));
                if (est > maxLines) { maxLines = est; maxIds.Clear(); }
                if (est == maxLines) maxIds.Add(def.SkillId);
                if (detail.Length > maxLen) maxLen = detail.Length;
                int n;
                hist.TryGetValue(est, out n);
                hist[est] = n + 1;
            }
            Assert.True(bad.Count == 0, string.Join("；", bad.GetRange(0, Math.Min(20, bad.Count))));
            Assert.Equal(3, maxLines);
            // 3 行行 = SHARED_WARCRY + W02_A07a + W20_A07a（后两条是段① 97 字换行 2 行 + 段② 1 行；B20 报告口径把段① 记 1 行）
            Assert.Contains("SHARED_WARCRY", maxIds);
            Assert.Equal(3, maxIds.Count);
            Assert.True(maxLen <= 200, "最长详情超 200 字：" + maxLen);
            // 详情栏 116 高（正文可视 116−34=82 canvas；行高 14.36）≥ 最长 3 行
            Assert.True(116f - 34f >= maxLines * 14.36f, "详情栏 116 装不下最长 " + maxLines + " 行");
            // 行数分布锚（B24 实测：1 行 524 / 2 行 555 / 3 行 3）
            // [规格同步 · 2026-12-25 条件型被动扩充批] +480 条单键被动：428 条 1 行（单键无条件）、52 条 hp_below 2 行（多一行条件）
            // ⇒ 1 行 524 → 952 / 2 行 555 → 607 / 3 行 3 不变（合计 1562）
            Assert.Equal(952, hist.ContainsKey(1) ? hist[1] : 0);
            Assert.Equal(607, hist.ContainsKey(2) ? hist[2] : 0);
            Assert.Equal(3, hist.ContainsKey(3) ? hist[3] : 0);

            // 最长行 SHARED_WARCRY：段① 不动（字面与 B20/B21 相同）+ 段② 未增项
            SkillDefV3 warcry = null;
            foreach (SkillDefV3 d in loaded.Defs) if (d != null && d.SkillId == "SHARED_WARCRY") warcry = d;
            Assert.NotNull(warcry);
            string wd = GrowthRoutePreviewRules.BuildSlotDetailText(warcry, 764f, 423f);
            // [规格同步 · 2026-12-25 组合拳批] SHARED_WARCRY 只改 payload duration 5→7.508（Step1 豁免行：cd/魂力未动）
            Assert.EndsWith("\n冷却 30 秒、魂力 40、减速 持续 7.5 秒、半径范围 10 米", wd, StringComparison.Ordinal);
            Assert.Equal(180, wd.Length);
        }

        [Fact]
        public void SectionOne_Unchanged_BuildSlotDetailTextFirstSectionEqualsPreview()
        {
            // 段①「本槽生效数值」不动：对全库 1082 条，详情首段逐字 = 既有口径拼装（Label + TargetText + 方向箭头）
            SkillBaselineLoadResult loaded = LoadShippedV4();
            foreach (SkillDefV3 def in loaded.Defs)
            {
                if (def == null) continue;
                string detail = GrowthRoutePreviewRules.BuildSlotDetailText(def, 764f, 423f);
                List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 764f, 423f);
                if (items.Count == 0) continue;
                var sb = new System.Text.StringBuilder();
                sb.Append(GrowthRoutePreviewRules.SlotEffectivePrefixZh).Append(GrowthRoutePreviewRules.FormatYear(423)).Append("）：");
                for (int i = 0; i < items.Count; i++)
                {
                    if (i > 0) sb.Append(GrowthRoutePreviewRules.SlotEffectiveItemsSeparatorZh);
                    sb.Append(items[i].Label).Append(' ').Append(items[i].TargetText);
                    if (items[i].Direction == GrowthDirection.Up) sb.Append(" ↑");
                    else if (items[i].Direction == GrowthDirection.Down) sb.Append(" ↓");
                }
                Assert.True(detail.StartsWith(sb.ToString(), StringComparison.Ordinal),
                    def.SkillId + ": 段① 被改动（应逐字等于既有预览口径）");
            }
        }

        // ---------------- 4. B24 同批：damage_taken_pct 措辞改正（「受伤增幅」→「减伤」）数据面锁 ----------------

        [Fact]
        public void ShippedV4_NoInvertedDamageTakenWording_WholeLibraryAndSource()
        {
            // 运行期该值是减伤（CombatPipeline 乘 1−pct/100；StatusGridFormatter/IconRegistry 叫「减伤」）⇒
            // 旧词「受伤增幅」必须从全库数据 + 自动描述 + 源码里消失。
            SkillBaselineLoadResult loaded = LoadShippedV4();
            int rows = 0, autoWithJianShang = 0;
            foreach (SkillDefV3 def in loaded.Defs)
            {
                if (def == null) continue;
                rows++;
                Assert.DoesNotContain("受伤增幅", def.DisplayDesc ?? "", StringComparison.Ordinal);
                Assert.DoesNotContain("受伤增幅", SkillForgeDescription.Generate(def) ?? "", StringComparison.Ordinal);
                if (def.DescAuto && (def.DisplayDesc ?? "").Contains("减伤", StringComparison.Ordinal)) autoWithJianShang++;
            }
            Assert.Equal(1562, rows);
            // 39 条 desc_auto 行（内含 damage_taken_pct 的全部 auto 行）现在写「减伤」
            Assert.Equal(39, autoWithJianShang);

            // 词表单源：SkillForgeFieldLabels.Stat / ForgeStatVocabulary 的 damage_taken_pct 中文标签 = 「减伤」
            Assert.Equal("减伤", SkillForgeFieldLabels.Stat("damage_taken_pct"));
            Assert.Equal("减伤 +%", ForgeStatVocabulary.LabelOf("damage_taken_pct"));

            // 源码面：全 src 不得再出现「受伤增幅」/「受到伤害 +%」这句话（旧反义标签）
            string root = Path.Combine(RepoRoot(), "src");
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string norm = file.Replace('\\', '/');
                if (norm.Contains("/bin/") || norm.Contains("/obj/")) continue;
                string text = SourceLockKit.StripComments(File.ReadAllText(file).Replace("\r\n", "\n"));
                Assert.DoesNotContain("受伤增幅", text, StringComparison.Ordinal);
            }
        }
    }
}
