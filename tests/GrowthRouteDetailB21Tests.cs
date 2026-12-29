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
    // 可视化成长路线 · B21（2026-12-26 尘拍板）：「不缩放项」段补齐 层数 / 触发次数 / 几何 / 引导
    //   全部加在 GrowthRoutePreviewRules.BuildDetailUnscaledItems（无方向箭头、只列有值的项、词表走既有单源）：
    //     · 层数：apply_buff 的 max_stacks → SkillForgeDescription.MaxStacksZh（不叠加 / 最多叠 N 层）
    //     · 触发次数：attack_charges → 「可用 N 次」；赋能窗口 N 次/秒；反击窗口 N 秒 + 可反击 N 次
    //     · 几何：目标层 射程/半径范围/长度/宽度；领域 区域半径 + 区域持续；投射物 飞行速度/数量/命中半径/溅射半径；
    //             赋能 波及半径（赋能行的目标层几何是草稿残留，不列）
    //     · 引导：channel_hold → 「引导 N 秒（每秒消耗 X 魂力）」（SkillForgeDescription.ChannelDurationText）；蓄力齐放
    //   B24（2026-12-26）：段② 改按「工坊参数全集逐键规则表」（GrowthDetailFieldRules）产出，本类逐字期望同步新输出
    //     （新增：领域扣量/跟随施法者/每跳间隔 · 冲刺速度 · 齐射间隔/天降/出生高度/穿透/模型放大 等）。
    // ============================================================================================
    public sealed class GrowthRouteDetailB21Tests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static SkillBaselineLoadResult LoadShippedV4()
        {
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json"));
            Assert.Equal(SkillBaselineLoadStatus.Loaded, loaded.Status);
            Assert.True(loaded.Defs != null && loaded.Defs.Count > 1000, "内置库条数异常");
            return loaded;
        }

        private static SkillDefV3 Find(string skillId)
        {
            foreach (SkillDefV3 d in LoadShippedV4().Defs)
            {
                if (d != null && string.Equals(d.SkillId, skillId, StringComparison.Ordinal)) return d;
            }
            return null;
        }

        private static string Fmt(float v)
        {
            return v.ToString("0.#", CultureInfo.InvariantCulture);
        }

        private static Dictionary<string, string> P(SkillDefPayloadV3 p)
        {
            return p == null ? new Dictionary<string, string>(StringComparer.Ordinal) : (p.Params ?? new Dictionary<string, string>(StringComparer.Ordinal));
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

        private static void AssertHas(List<string> items, string token, string skillId)
        {
            for (int i = 0; i < items.Count; i++)
                if (string.Equals(items[i], token, StringComparison.Ordinal)) return;
            Assert.Fail(skillId + " 缺不缩放项「" + token + "」，实得：" + string.Join(" | ", items));
        }

        // ---------------- 1. 真值：代表技能的不缩放项逐字 ----------------

        [Fact]
        public void BuildDetailUnscaledItems_ShippedSamples_Exact()
        {
            // 万剑归宗：引导 + 蓄力齐放 + 投射物几何（B21 四类都齐） + B24 齐射间隔
            Assert.Equal(new[]
                {
                    "冷却 21 秒", "魂力 15", "引导 6 秒（每秒消耗 11 魂力）", "蓄力齐放",
                    "半径范围 3 米", "射程 25 米", "飞行速度 24", "齐射间隔 0.5 秒",
                },
                GrowthRoutePreviewRules.BuildDetailUnscaledItems(Find("W01_A02a")));
            // 铁壁（第2档）：apply_buff max_stacks=1 ⇒ 不叠加；damage_taken_pct attack_charges=3 ⇒ 可用 3 次
            // [规格同步 · 2026-12-25 组合拳批] Step1：cd/魂力 → 1/1（下列样例同为冷却 1 秒、魂力 1）；
            //   W01_A05a 另因 toggle.drain 清零不再出「每秒扣魂力 1.5%」，payload duration 1.2→10。
            Assert.Equal(new[] { "冷却 15 秒", "魂力 24", "不叠加", "可用 3 次" },
                GrowthRoutePreviewRules.BuildDetailUnscaledItems(Find("W20_A07a")));
            // 盾牌猛击：反击窗口 6 秒 + 可反击 3 次（reactive_window）
            Assert.Equal(new[] { "冷却 15 秒", "魂力 24", "眩晕 持续 1.5 秒", "反击窗口 6 秒", "可反击 3 次" },
                GrowthRoutePreviewRules.BuildDetailUnscaledItems(Find("W18_A01b")));
            // 剑阵束缚（领域）：区域半径 / 区域持续（+ 减速持续 + B24 每秒扣魂力/跟随施法者）
            Assert.Equal(new[] { "冷却 10 秒", "魂力 18", "减速 持续 10 秒", "区域半径 10 米", "区域持续 15 秒", "每秒扣魂力 1.5%", "跟随施法者" },
                GrowthRoutePreviewRules.BuildDetailUnscaledItems(Find("W01_A05a")));
            // 枪阵（投射物）：数量 + 溅射半径（+ B24 天降/出生高度）
            Assert.Equal(new[]
                {
                    "冷却 6 秒", "魂力 18", "半径范围 5 米", "射程 12 米", "飞行速度 20", "数量 6 发", "溅射半径 1.5 米",
                    "天降", "出生高度 20 米",
                },
                GrowthRoutePreviewRules.BuildDetailUnscaledItems(Find("W04_A06a")));
            // 突刺（DashMove）：冲刺距离（既有） + 不叠加 + 目标层几何
            Assert.Equal(new[] { "冷却 6 秒", "魂力 10", "冲刺距离 16 米", "不叠加", "半径范围 3.5 米", "射程 12 米" },
                GrowthRoutePreviewRules.BuildDetailUnscaledItems(Find("W04_A01a")));
            // 护盾：payload 半径（缩放项）与目标层半径范围（8 米）分开列
            List<string> shield = GrowthRoutePreviewRules.BuildDetailUnscaledItems(Find("W10_A06a"));
            AssertHas(shield, "半径范围 8 米", "W10_A06a");
            Assert.Contains("半径 9 米 ↓", GrowthRoutePreviewRules.BuildSlotDetailText(Find("W10_A06a"), 764f, 423f), StringComparison.Ordinal);
            // 被动：无新增不缩放项
            Assert.Empty(GrowthRoutePreviewRules.BuildDetailUnscaledItems(Find("W01_P02a")));
        }

        // ---------------- 2. 数据面：全 1082 条逐条对照 ----------------

        [Fact]
        public void ShippedV4_UnscaledFacts_CoverStacksChargesGeometryAndChannel()
        {
            SkillBaselineLoadResult loaded = LoadShippedV4();
            var bad = new List<string>();
            int channelRows = 0, chargeReleaseRows = 0, empowerWindowRows = 0, reactiveRows = 0;
            int stackRows = 0, chargeRows = 0, rangeRows = 0, radiusRows = 0, lineRows = 0;
            int zoneRows = 0, speedRows = 0, hitRadiusRows = 0, splashRows = 0, volleyCountRows = 0, hitRadiusEmpowerRows = 0;

            foreach (SkillDefV3 def in loaded.Defs)
            {
                if (def == null) continue;
                string detail = GrowthRoutePreviewRules.BuildSlotDetailText(def, 764f, 423f);
                List<string> items = GrowthRoutePreviewRules.BuildDetailUnscaledItems(def);
                for (int i = 0; i < items.Count; i++)
                {
                    if (!detail.Contains(items[i], StringComparison.Ordinal))
                        bad.Add(def.SkillId + ": 详情缺不缩放项「" + items[i] + "」");
                }
                Dictionary<string, string> dp = def.DeliveryParams ?? new Dictionary<string, string>(StringComparer.Ordinal);
                Dictionary<string, string> tp = def.TargetParams ?? new Dictionary<string, string>(StringComparer.Ordinal);

                // ① 引导（channel_hold）与蓄力齐放（charge_release）
                if (def.Delivery == SkillDelivery.ChannelHold || SkillChannelCarrierRules.IsChannelModifierOn(dp))
                {
                    channelRows++;
                    string lead = SkillForgeDescription.ChannelDurationText(def);
                    if (lead.Length == 0 || !detail.Contains(lead, StringComparison.Ordinal))
                        bad.Add(def.SkillId + ": 缺引导项「" + lead + "」");
                    if (def.SpiritDrainPerSec > 0f && !detail.Contains("每秒消耗", StringComparison.Ordinal))
                        bad.Add(def.SkillId + ": 引导缺「每秒消耗」");
                }
                if (SkillChannelCarrierRules.IsChargeReleaseOn(dp))
                {
                    chargeReleaseRows++;
                    if (!detail.Contains(SkillForgeFieldLabels.ParamKey(SkillChannelCarrierRules.ChargeReleaseParamKey), StringComparison.Ordinal))
                        bad.Add(def.SkillId + ": 缺蓄力齐放");
                }

                // ② 赋能窗口 + 赋能行不列目标层几何（迁移草稿残留，运行期不读）
                if (def.Delivery == SkillDelivery.Empower && def.Empower != null)
                {
                    SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(def.Empower);
                    if (spec.Enabled)
                    {
                        if (spec.CountLimited && spec.WindowCount > 0)
                        {
                            empowerWindowRows++;
                            if (!detail.Contains("赋能窗口 " + spec.WindowCount.ToString(CultureInfo.InvariantCulture) + " 次", StringComparison.Ordinal))
                                bad.Add(def.SkillId + ": 缺赋能窗口次数");
                        }
                        if (spec.TimeLimited && spec.WindowTime > 0f)
                        {
                            empowerWindowRows++;
                            if (!detail.Contains("赋能窗口 " + Fmt(spec.WindowTime) + " 秒", StringComparison.Ordinal))
                                bad.Add(def.SkillId + ": 缺赋能窗口时长");
                        }
                        if (spec.HitRadius > 0f)
                        {
                            hitRadiusEmpowerRows++;
                            if (!detail.Contains("波及半径 " + Fmt(spec.HitRadius) + " 米", StringComparison.Ordinal))
                                bad.Add(def.SkillId + ": 缺波及半径");
                        }
                    }
                    if (detail.Contains("射程 ", StringComparison.Ordinal) || detail.Contains("半径范围 ", StringComparison.Ordinal))
                        bad.Add(def.SkillId + ": 赋能行不应列目标层几何（草稿残留）");
                }

                // ③ 反击窗口
                if (SkillReactiveRules.IsReactiveRow(def.Delivery, dp))
                {
                    reactiveRows++;
                    string w = Param(dp, "window");
                    if (w.Length > 0 && !detail.Contains("反击窗口 " + Fmt(SkillReactiveRules.SanitizeWindow(Num(dp, "window"))) + " 秒", StringComparison.Ordinal))
                        bad.Add(def.SkillId + ": 缺反击窗口秒数");
                    if (Param(dp, "charges").Length > 0 && !detail.Contains("可反击 ", StringComparison.Ordinal))
                        bad.Add(def.SkillId + ": 缺可反击次数");
                }

                // ④ 层数 / 核销次数（payload 层）
                foreach (SkillDefPayloadV3 p in AllPayloads(def))
                {
                    Dictionary<string, string> pr = P(p);
                    if (p.Kind == SkillPayloadKind.ApplyBuff && Param(pr, "max_stacks").Length > 0)
                    {
                        string zh = SkillForgeDescription.MaxStacksZh(p);
                        if (zh.Length > 0)
                        {
                            stackRows++;
                            if (!detail.Contains(zh, StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺层数项「" + zh + "」");
                        }
                    }
                    int charges = SkillForgeDescription.AttackCharges(p);
                    if (charges > 0)
                    {
                        chargeRows++;
                        if (!detail.Contains("可用 " + charges.ToString(CultureInfo.InvariantCulture) + " 次", StringComparison.Ordinal))
                            bad.Add(def.SkillId + ": 缺可用次数");
                    }
                }

                // ⑤ 几何
                if (def.Delivery == SkillDelivery.PersistentZone)
                {
                    zoneRows++;
                    if (!detail.Contains("区域半径 " + Fmt(SkillForgeDescription.ZoneRadius(def)) + " 米", StringComparison.Ordinal))
                        bad.Add(def.SkillId + ": 缺区域半径");
                    float zd = Num(dp, "duration");
                    if (zd > 0f && !detail.Contains("区域持续 " + Fmt(zd) + " 秒", StringComparison.Ordinal))
                        bad.Add(def.SkillId + ": 缺区域持续");
                }
                if (def.Delivery != SkillDelivery.Empower)
                {
                    float range = Num(tp, "range");
                    if (range > 0f)
                    {
                        rangeRows++;
                        if (!detail.Contains("射程 " + Fmt(range) + " 米", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺射程");
                    }
                    float radius = Num(tp, "radius");
                    if (radius > 0f && def.Delivery != SkillDelivery.PersistentZone)
                    {
                        radiusRows++;
                        if (!detail.Contains("半径范围 " + Fmt(radius) + " 米", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺半径范围");
                    }
                    float len = Num(tp, "length");
                    if (len > 0f)
                    {
                        lineRows++;
                        if (!detail.Contains("长度 " + Fmt(len) + " 米", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺长度");
                        if (!detail.Contains("宽度 " + Fmt(Num(tp, "width")) + " 米", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺宽度");
                    }
                }
                if (def.Delivery == SkillDelivery.Projectile)
                {
                    float speed = Num(dp, "speed");
                    if (speed > 0f)
                    {
                        speedRows++;
                        if (!detail.Contains("飞行速度 " + Fmt(SkillVolleyLayoutRules.ResolveSpeed(speed)), StringComparison.Ordinal))
                            bad.Add(def.SkillId + ": 缺飞行速度");
                    }
                    float hit = Num(dp, "hit_radius");
                    if (hit > 0f)
                    {
                        hitRadiusRows++;
                        if (!detail.Contains("命中半径 " + Fmt(hit) + " 米", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺命中半径");
                    }
                    float splash = Num(dp, "splash_radius");
                    if (splash > 0f)
                    {
                        splashRows++;
                        if (!detail.Contains("溅射半径 " + Fmt(splash) + " 米", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺溅射半径");
                    }
                    if (Num(dp, "count") > 1f)
                    {
                        volleyCountRows++;
                        if (!detail.Contains("数量 ", StringComparison.Ordinal)) bad.Add(def.SkillId + ": 缺数量");
                    }
                }
            }

            Assert.True(bad.Count == 0, string.Join("；", bad.GetRange(0, Math.Min(25, bad.Count))));
            // 数据面规模锚（v4 实读；防「扫描空转」）
            Assert.Equal(2, channelRows);
            Assert.Equal(2, chargeReleaseRows);
            Assert.Equal(140, empowerWindowRows);
            Assert.Equal(4, reactiveRows);
            Assert.Equal(16, stackRows);   // payload 级计数（max_stacks=1 的 apply_buff 块；行级去重后 11 行含「不叠加」）
            Assert.Equal(13, chargeRows);
            Assert.Equal(108, rangeRows);
            Assert.Equal(158, radiusRows);
            Assert.Equal(37, lineRows);
            Assert.Equal(58, zoneRows);
            Assert.Equal(16, speedRows);
            Assert.Equal(9, hitRadiusRows);
            Assert.Equal(5, splashRows);
            Assert.Equal(1, volleyCountRows);
            Assert.Equal(3, hitRadiusEmpowerRows);
        }

        [Fact]
        public void ShippedV4_Truthfulness_NoStackWordOnUnconsumedDotMaxStacks()
        {
            // W06_A03a（apply_debuff:dot, max_stacks=5）：运行期零消费层数（描述层同样不印「N 层」假话）⇒ 详情不得出现层数项
            SkillDefV3 dot = Find("W06_A03a");
            Assert.NotNull(dot);
            string detail = GrowthRoutePreviewRules.BuildSlotDetailText(dot, 764f, 423f);
            Assert.DoesNotContain("最多叠", detail, StringComparison.Ordinal);
            Assert.DoesNotContain("不叠加", detail, StringComparison.Ordinal);
            // 全库当前没有「最多叠 N 层」（被运行期消费的 max_stacks 均为 1 ⇒ 不叠加）
            foreach (SkillDefV3 def in LoadShippedV4().Defs)
            {
                if (def == null) continue;
                string d = GrowthRoutePreviewRules.BuildSlotDetailText(def, 764f, 423f);
                Assert.DoesNotContain("最多叠", d, StringComparison.Ordinal);
            }
        }

        // ---------------- 3. 源码锁：走既有单源、不硬写文案/数字 ----------------

        [Fact]
        public void SourceLock_DetailUnscaledFacts_UseSingleSourceHelpers()
        {
            // B24：段② 实现搬进 GrowthDetailFieldRules（「键→显示规则」一张表）；本锁改为对该文件的单源转调断言。
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "GrowthRoutePreviewRules.cs"));
            string build = SourceLockKit.ExtractMethodBody(core, "public static List<string> BuildDetailUnscaledItems(SkillDefV3 def)");
            Assert.Contains("GrowthDetailFieldRules.BuildItems(def)", build, StringComparison.Ordinal);
            Assert.DoesNotContain("catch", build, StringComparison.Ordinal);
            // 段② 不得再在本文件出现第二份文案（规则表独占；层数/引导文案单源在 SkillForgeDescription）
            Assert.DoesNotContain("不叠加", core, StringComparison.Ordinal);
            Assert.DoesNotContain("最多叠", core, StringComparison.Ordinal);

            string rules = SourceLockKit.StripComments(ReadSource("src", "Core", "GrowthDetailFieldRules.cs"));
            // 单源转调（层数 / 核销次数 / 引导 / 区域半径 / 赋能窗口 / 反击窗口 / 载体键 / 参数标签 / 弹道速度）
            Assert.Contains("SkillForgeDescription.MaxStacksZh(p)", rules, StringComparison.Ordinal);
            Assert.Contains("SkillForgeDescription.AttackCharges(", rules, StringComparison.Ordinal);
            Assert.Contains("SkillForgeDescription.ChannelDurationText(def)", rules, StringComparison.Ordinal);
            Assert.Contains("SkillForgeDescription.ZoneRadius(def)", rules, StringComparison.Ordinal);
            Assert.Contains("SkillEmpowerRules.Resolve(def.Empower)", rules, StringComparison.Ordinal);
            Assert.Contains("SkillReactiveRules.IsReactiveRow(def.Delivery, dp)", rules, StringComparison.Ordinal);
            Assert.Contains("SkillReactiveRules.SanitizeWindow(", rules, StringComparison.Ordinal);
            Assert.Contains("SkillChannelCarrierRules.IsChannelModifierOn(def.DeliveryParams)", rules, StringComparison.Ordinal);
            Assert.Contains("SkillChannelCarrierRules.IsChargeReleaseOn(def.DeliveryParams)", rules, StringComparison.Ordinal);
            Assert.Contains("SkillChannelCarrierRules.ChargeReleaseParamKey", rules, StringComparison.Ordinal);
            Assert.Contains("SkillForgeFieldLabels.ParamKey(", rules, StringComparison.Ordinal);
            Assert.Contains("SkillForgeFieldLabels.Stat(", rules, StringComparison.Ordinal);
            Assert.Contains("SkillVolleyLayoutRules.ResolveSpeed(speed)", rules, StringComparison.Ordinal);
            // B24 新增项单源（加成项 · 跳间隔/跟随 · 弹道消毒 · 召唤/重定向 · 免死/闪烁键）
            Assert.Contains("SkillBoostRules.Describe(def)", rules, StringComparison.Ordinal);
            Assert.Contains("SkillZoneTimingRules.ResolveTickInterval(raw)", rules, StringComparison.Ordinal);
            Assert.Contains("ZoneFollowRules.IsFollowOn(def.DeliveryParams)", rules, StringComparison.Ordinal);
            Assert.Contains("SkillProjectileExtras.ResolveWeaponScale(raw)", rules, StringComparison.Ordinal);
            Assert.Contains("SummonParams.TryParse(", rules, StringComparison.Ordinal);
            Assert.Contains("RedirectParams.TryParse(", rules, StringComparison.Ordinal);
            Assert.Contains("BlinkOnHitRules.HitImmuneWireName", rules, StringComparison.Ordinal);
            Assert.Contains("DeathWardSaveRules.OnLethalHealPctKey", rules, StringComparison.Ordinal);
            // 规则键单源：层名取 ForgeFieldMetaTable.Layer*（禁手写字面量第二源）
            Assert.Contains("ForgeFieldMetaTable.LayerDeliveryZone", rules, StringComparison.Ordinal);
            Assert.Contains("ForgeFieldMetaTable.LayerTarget", rules, StringComparison.Ordinal);
            Assert.DoesNotContain("catch", rules, StringComparison.Ordinal);
            // 硬写禁止：层数文案只在 SkillForgeDescription 单源（规则表不得出现字面量）
            Assert.DoesNotContain("不叠加", rules, StringComparison.Ordinal);
            Assert.DoesNotContain("最多叠", rules, StringComparison.Ordinal);

            // SkillForgeDescription 侧的 B21 公开单源助手必须存在
            string desc = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillForgeDescription.cs"));
            Assert.Contains("public static string ChannelDurationText(SkillDefV3 def)", desc, StringComparison.Ordinal);
            Assert.Contains("public static string MaxStacksZh(SkillDefPayloadV3 p)", desc, StringComparison.Ordinal);
            Assert.Contains("public static int AttackCharges(SkillDefPayloadV3 p)", desc, StringComparison.Ordinal);
            Assert.Contains("public static float ZoneRadius(SkillDefV3 def)", desc, StringComparison.Ordinal);
        }
    }
}
