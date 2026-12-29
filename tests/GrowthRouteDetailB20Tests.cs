using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 可视化成长路线 · B20（2026-12-23 尘改口径）：「选技详情只放类型 + 数值，不放技能介绍文案」
    //   ① 类型徽章（标题里）：补「形态」维度（赋能 / 领域 / 远程）——回答「主动还是被动、远程还是赋能、领域还是什么」；
    //   ② 详情正文 = 数值明细：全部 BuildSkillPreview items 逐项（带 ↑↓，不截断）+ 不缩放关键项
    //      （BuildUnscaledItems + apply_debuff / dot 的持续时长，无箭头）；
    //   ③ 不再放 display_desc 长文（手写/自动一样）；B19 的手写小字标注下线；
    //   ④ 面板几何：详情栏 116（正文可视 82 canvas ≈ 5.7 行 ≥ 全库最长 3 行 = SHARED_WARCRY）、面板回 720、两钮回 -644。
    // ============================================================================================
    public sealed class GrowthRouteDetailB20Tests
    {
        private const string PanelFile = "GrowthRoutePanel.cs";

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

        private static SkillDefV3 Def(SkillDelivery delivery, params SkillPayloadKind[] kinds)
        {
            var d = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "T", Name = "测试", Delivery = delivery };
            for (int i = 0; i < kinds.Length; i++) d.Payloads.Add(new SkillDefPayloadV3 { Kind = kinds[i] });
            return d;
        }

        // ---------------- 1. 徽章：补「形态」维度（赋能 / 领域 / 远程） ----------------

        [Fact]
        public void PickerTypeBadgeZh_ShapeDimension_FromDelivery()
        {
            // 形态只在三档 Delivery 上给词（v4 578 条 active：Empower 140 / PersistentZone 58 / Projectile 16）
            Assert.Equal("主动·伤害·赋能", GrowthRoutePickRules.PickerTypeBadgeZh("active", Def(SkillDelivery.Empower, SkillPayloadKind.Damage)));
            Assert.Equal("主动·减益·领域", GrowthRoutePickRules.PickerTypeBadgeZh("active", Def(SkillDelivery.PersistentZone, SkillPayloadKind.ApplyDebuff)));
            Assert.Equal("主动·伤害·远程", GrowthRoutePickRules.PickerTypeBadgeZh("active", Def(SkillDelivery.Projectile, SkillPayloadKind.Damage)));
            // Instant / DashMove 不加形态词（DashMove 纯位移的类别本身就是「位移」）
            Assert.Equal("主动·伤害", GrowthRoutePickRules.PickerTypeBadgeZh("active", Def(SkillDelivery.Instant, SkillPayloadKind.Damage)));
            Assert.Equal("主动·位移", GrowthRoutePickRules.PickerTypeBadgeZh("active", Def(SkillDelivery.DashMove)));
            Assert.Equal("主动·伤害", GrowthRoutePickRules.PickerTypeBadgeZh("active", Def(SkillDelivery.DashMove, SkillPayloadKind.Damage)));
            // 无类别但有形态：主动 + 形态
            Assert.Equal("主动·赋能", GrowthRoutePickRules.PickerTypeBadgeZh("active", Def(SkillDelivery.Empower)));
            // 被动 / 真身 / 未知 / null
            Assert.Equal("被动", GrowthRoutePickRules.PickerTypeBadgeZh("passive", Def(SkillDelivery.Empower, SkillPayloadKind.ApplyBuff)));
            Assert.Equal("真身", GrowthRoutePickRules.PickerTypeBadgeZh("truebody", Def(SkillDelivery.Instant)));
            Assert.Equal("主动", GrowthRoutePickRules.PickerTypeBadgeZh("active", null));
            Assert.Equal("", GrowthRoutePickRules.PickerTypeBadgeZh("weird", Def(SkillDelivery.Instant)));
        }

        [Fact]
        public void DeliveryShapeZh_OnlyThreeWords_AndEmptyForOthers()
        {
            Assert.Equal("赋能", GrowthRoutePickRules.DeliveryShapeZh(Def(SkillDelivery.Empower)));
            Assert.Equal("领域", GrowthRoutePickRules.DeliveryShapeZh(Def(SkillDelivery.PersistentZone)));
            Assert.Equal("远程", GrowthRoutePickRules.DeliveryShapeZh(Def(SkillDelivery.Projectile)));
            Assert.Equal("", GrowthRoutePickRules.DeliveryShapeZh(Def(SkillDelivery.Instant)));
            Assert.Equal("", GrowthRoutePickRules.DeliveryShapeZh(Def(SkillDelivery.DashMove)));
            Assert.Equal("", GrowthRoutePickRules.DeliveryShapeZh(Def(SkillDelivery.ChannelHold)));
            Assert.Equal("", GrowthRoutePickRules.DeliveryShapeZh(Def(SkillDelivery.ReactiveWindow)));
            Assert.Equal("", GrowthRoutePickRules.DeliveryShapeZh(null));
        }

        [Fact]
        public void ShippedV4_Badges_ShapeOnlyWhereDataSupports()
        {
            SkillBaselineLoadResult loaded = LoadShippedV4();
            int empower = 0, zone = 0, ranged = 0, active = 0;
            foreach (SkillDefV3 def in loaded.Defs)
            {
                if (def == null) continue;
                if (def.Kind != SkillDefKind.Active) continue;
                active++;
                string type = "active";
                string badge = GrowthRoutePickRules.PickerTypeBadgeZh(type, def);
                Assert.False(string.IsNullOrEmpty(badge), def.SkillId + " active 徽章为空");
                Assert.StartsWith("主动", badge, StringComparison.Ordinal);
                string shape = GrowthRoutePickRules.DeliveryShapeZh(def);
                if (shape.Length > 0) Assert.Contains("·" + shape, badge, StringComparison.Ordinal);
                if (def.Delivery == SkillDelivery.Empower) { empower++; Assert.Contains("·赋能", badge, StringComparison.Ordinal); }
                if (def.Delivery == SkillDelivery.PersistentZone) { zone++; Assert.Contains("·领域", badge, StringComparison.Ordinal); }
                if (def.Delivery == SkillDelivery.Projectile) { ranged++; Assert.Contains("·远程", badge, StringComparison.Ordinal); }
                // 不自造无数据支撑的形态词（白名单校验）
                foreach (string bad in new[] { "·近战", "·范围", "·单体", "·瞬发", "·连锁", "·反应" })
                    Assert.DoesNotContain(bad, badge, StringComparison.Ordinal);
            }
            Assert.True(active >= 570, "active 条数异常：" + active);
            Assert.True(empower > 0 && zone > 0 && ranged > 0, "形态词没有数据支撑：" + empower + "/" + zone + "/" + ranged);
            // 实读 v4 代表：
            Assert.Equal("主动·伤害·赋能", GrowthRoutePickRules.PickerTypeBadgeZh("active", Find("W01_A01a")));   // 剑气斩
            Assert.Equal("主动·减益·赋能", GrowthRoutePickRules.PickerTypeBadgeZh("active", Find("W01_A03a")));   // 破军势
            Assert.Equal("主动·减益·领域", GrowthRoutePickRules.PickerTypeBadgeZh("active", Find("W01_A05a")));   // 剑阵束缚
            Assert.Equal("主动·伤害·远程", GrowthRoutePickRules.PickerTypeBadgeZh("active", Find("W01_A02a")));   // 万剑归宗
            Assert.Equal("主动·伤害", GrowthRoutePickRules.PickerTypeBadgeZh("active", Find("W06_A01a")));         // 影袭（DashMove）
            Assert.Equal("被动", GrowthRoutePickRules.PickerTypeBadgeZh("passive", Find("W01_P02a")));              // 锋锐
        }

        // ---------------- 2. 详情正文 = 数值明细（build 真值） ----------------

        [Fact]
        public void BuildSlotDetailText_ShippedSamples_Exact()
        {
            // [规格同步 · 2026-12-25 组合拳批] 样例期望串按新数据同步（cd/魂力→1/1、若干 duration/value 放大、drain 清零）
            // B21 把不缩放项补齐（层数/次数/几何/引导/窗口）；B24 把段② 改按「工坊参数全集逐键规则表」
            // （GrowthDetailFieldRules）产出并补了 领域扣量/跟随施法者 · 齐射间隔 等 ⇒ 本用例期望串同步（段① 未动）。
            const string pre = "本槽生效数值（上限 423 年）：";
            // 剑气斩（赋能）：伤害倍率 + 不缩放项（冷却/魂力 + B21 赋能窗口 6 秒）
            Assert.Equal(pre + "伤害倍率 0.2 ↓\n冷却 8 秒、魂力 15、赋能窗口 6 秒",
                GrowthRoutePreviewRules.BuildSlotDetailText(Find("W01_A01a"), 764f, 423f));
            // 破军势（赋能·减益）：破甲 + 不缩放项（冷却/魂力/破甲持续 3.5 秒←apply_debuff duration 运行期不缩 + 赋能窗口 5 秒）
            Assert.Equal(pre + "破甲 13.7 ↓\n冷却 10 秒、魂力 18、破甲 持续 4.1 秒、赋能窗口 5 秒",
                GrowthRoutePreviewRules.BuildSlotDetailText(Find("W01_A03a"), 764f, 423f));
            // 剑阵束缚（领域·减益）：减速 + 不缩放项（含减速持续 1.2 秒 + B21 区域半径/区域持续 + B24 每秒扣魂力/跟随施法者）
            Assert.Equal(pre + "减速 +74.6% ↓\n冷却 10 秒、魂力 18、减速 持续 10 秒、区域半径 10 米、区域持续 15 秒、每秒扣魂力 1.5%、跟随施法者",
                GrowthRoutePreviewRules.BuildSlotDetailText(Find("W01_A05a"), 764f, 423f));
            // 锋锐（被动）：passive_effects 逐项，无冷却/魂力/不缩放项（B21 后仍无）
            Assert.Equal(pre + "暴击率 +14% ↓、暴击伤害 +23.3% ↓",
                GrowthRoutePreviewRules.BuildSlotDetailText(Find("W01_P02a"), 764f, 423f));
            // 万剑归宗（远程·B21 引导/蓄力/几何 + B24 齐射间隔）：
            Assert.Equal(pre + "伤害倍率 1.04 ↓\n冷却 21 秒、魂力 15、引导 6 秒（每秒消耗 11 魂力）、蓄力齐放、半径范围 3 米、射程 25 米、飞行速度 24、齐射间隔 0.5 秒",
                GrowthRoutePreviewRules.BuildSlotDetailText(Find("W01_A02a"), 764f, 423f));
            // 同档（preset == target）无方向箭头
            string same = GrowthRoutePreviewRules.BuildSlotDetailText(Find("W01_A03a"), 423f, 423f);
            Assert.Equal(pre + "破甲 13.7\n冷却 10 秒、魂力 18、破甲 持续 4.1 秒、赋能窗口 5 秒", same);
            Assert.DoesNotContain("↓", same, StringComparison.Ordinal);
            Assert.DoesNotContain("↑", same, StringComparison.Ordinal);

            // 空 def / 空项
            Assert.Equal("", GrowthRoutePreviewRules.BuildSlotDetailText(null, 764f, 423f));
            Assert.Empty(GrowthRoutePreviewRules.BuildDetailUnscaledItems(null));
        }

        [Fact]
        public void ShippedV4_DetailText_IsNumbersOnly_AllItemsListed_NoDescriptionNoTruncation()
        {
            SkillBaselineLoadResult loaded = LoadShippedV4();
            var bad = new List<string>();
            int withItems = 0;
            foreach (SkillDefV3 def in loaded.Defs)
            {
                if (def == null) continue;
                string detail = GrowthRoutePreviewRules.BuildSlotDetailText(def, 764f, 423f);
                if (string.IsNullOrEmpty(detail)) { bad.Add(def.SkillId + ": 详情为空"); continue; }

                // ① 不是介绍文案：不含句号（数值明细不是句子）；手写行：整段 display_desc 不得出现在详情里
                if (detail.Contains("。")) bad.Add(def.SkillId + ": 详情里出现句号（疑似介绍文案）");
                if (detail.Contains("…等")) bad.Add(def.SkillId + ": 详情出现「…等」截断（B20 要求全部逐项列出）");
                if (!def.DescAuto && !string.IsNullOrEmpty(def.DisplayDesc))
                {
                    string hw = def.DisplayDesc.Trim();
                    if (detail.Contains(hw)) bad.Add(def.SkillId + ": 手写 display_desc 被放进了详情");
                    if (hw.Length >= 6 && detail.Contains(hw.Substring(0, 6))) bad.Add(def.SkillId + ": 手写描述开头出现在详情");
                }
                if (def.DescAuto && !string.IsNullOrEmpty(def.DisplayDesc) && detail.Contains(def.DisplayDesc.Trim()))
                    bad.Add(def.SkillId + ": 自动描述文本被放进了详情");

                // ② 全部 BuildSkillPreview items 逐项在列（Label + 空格 + TargetText）
                List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 764f, 423f);
                if (items.Count > 0)
                {
                    withItems++;
                    for (int i = 0; i < items.Count; i++)
                    {
                        string expect = items[i].Label + " " + items[i].TargetText;
                        if (!detail.Contains(expect, StringComparison.Ordinal))
                            bad.Add(def.SkillId + ": 缺预览项「" + expect + "」");
                    }
                }
                // ③ 不缩放关键项在列（BuildUnscaledItems 逐项，无箭头）
                List<string> unscaled = GrowthRoutePreviewRules.BuildUnscaledItems(def);
                for (int i = 0; i < unscaled.Count; i++)
                {
                    if (!detail.Contains(unscaled[i], StringComparison.Ordinal))
                        bad.Add(def.SkillId + ": 缺不缩放项「" + unscaled[i] + "」");
                }
            }
            Assert.True(withItems >= 950, "有预览项的技能数异常：" + withItems);
            Assert.True(bad.Count == 0, string.Join("；", bad.GetRange(0, Math.Min(20, bad.Count))));
        }

        [Fact]
        public void ShippedV4_LongestDetail_SharedWarcry_AllElevenItemsListed()
        {
            SkillDefV3 def = Find("SHARED_WARCRY");
            Assert.NotNull(def);
            List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 764f, 423f);
            Assert.Equal(11, items.Count);
            string detail = GrowthRoutePreviewRules.BuildSlotDetailText(def, 764f, 423f);
            for (int i = 0; i < items.Count; i++)
                Assert.Contains(items[i].Label + " " + items[i].TargetText, detail, StringComparison.Ordinal);
            Assert.Contains("冷却 30 秒", detail, StringComparison.Ordinal);
            Assert.Contains("魂力 40", detail, StringComparison.Ordinal);
            Assert.DoesNotContain("…等", detail, StringComparison.Ordinal);
            // 最长详情正文 ≈ 168 字 → 在 944 宽 / 11px 下估 3 行（详情栏正文可视 ≈ 5.7 行，B20 几何锁见 DetailFollow）
            Assert.True(detail.Length <= 200, "最长详情长度超出预期：" + detail.Length);
        }

        // ---------------- 3. 面板源码锁：详情 = 徽章 + 数值明细，无介绍 ----------------

        [Fact]
        public void SourceLock_PanelDetail_OnlyBadgeAndNumbers_NoDescriptionNoNote()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", PanelFile));
            string body = SourceLockKit.ExtractMethodBody(code,
                "private static string BuildPickerDetailBody(SkillDefV3 def, int presetBonusYear, int targetBonusYear)");
            Assert.Contains("GrowthRoutePreviewRules.BuildSlotDetailText(def, presetBonusYear, targetBonusYear,", body, StringComparison.Ordinal);
            Assert.Contains("SkillSystem.SkillQualityStepPct", body, StringComparison.Ordinal);
            Assert.Contains("SkillSystem.SkillQualityCapPct", body, StringComparison.Ordinal);
            Assert.Contains("SkillSystem.SkillQualityYearEnabled", body, StringComparison.Ordinal);
            Assert.DoesNotContain("catch", body, StringComparison.Ordinal);

            // B20 反转：介绍文案 / 手写标注 / 自动描述全都不再出现在面板
            Assert.DoesNotContain("HandwrittenNote", code, StringComparison.Ordinal);
            Assert.DoesNotContain("GrowthRouteAutoDescRules", code, StringComparison.Ordinal);
            Assert.DoesNotContain("SkillForgeDescription", code, StringComparison.Ordinal);
            Assert.DoesNotContain("BuildSlotDescription", code, StringComparison.Ordinal);
            Assert.DoesNotContain("BuildSlotEffectiveLine", code, StringComparison.Ordinal);

            // 标题仍是「技能名 · 类型徽章」（徽章含形态词）；悬停回调里现算正文
            string row = SourceLockKit.ExtractMethodBody(code,
                "private void BuildPickerRow(SkillSystem.GrantPoolViewEntry v, GrowthRoutePickStatus status, int tier,");
            Assert.Contains("GrowthRoutePickRules.PickerTypeBadgeZh(v.Type, v.Def)", row, StringComparison.Ordinal);
            Assert.Contains("string tipTitle = typeBadge.Length > 0 ? rowName + \" · \" + typeBadge : rowName;", row, StringComparison.Ordinal);
            Assert.Contains("hover.PointerEntered = delegate (PointerEventData e) { ShowPickerTooltip(rt, tipTitle, BuildPickerDetailBody(hoverDef, hoverPresetYear, hoverTargetYear)); };", row, StringComparison.Ordinal);
            string detail = SourceLockKit.ExtractMethodBody(code, "private void RefreshPickerDetail(string skillId, int targetBonus)");
            Assert.Contains("GrowthRoutePickRules.PickerTypeBadgeZh(view.Type, def)", detail, StringComparison.Ordinal);
            Assert.Contains("BuildPickerDetailBody(def, presetBonus, targetBonus)", detail, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceLock_B20Geometry_DetailBar116_Panel720_ButtonsBackTo644()
        {
            string raw = ReadSource("src", PanelFile);
            string code = SourceLockKit.StripComments(raw);
            Assert.Contains("private const float PickerH = 720f;", raw, StringComparison.Ordinal);
            Assert.Contains("private const float PickerDetailH = 116f;", raw, StringComparison.Ordinal);
            Assert.Contains("new Vector2(-206f, -644f)", code, StringComparison.Ordinal);
            Assert.Contains("new Vector2(-64f, -644f)", code, StringComparison.Ordinal);
            // 徽章列加宽（8 字徽章「主动·伤害·赋能」）：类型 156..256、档位 260..306、预览 310..700（≤ 720 状态列左界）
            Assert.Contains("private const float PickerTypeW = 100f;", raw, StringComparison.Ordinal);
            Assert.Contains("private const float PickerTierX = 260f;", raw, StringComparison.Ordinal);
            Assert.Contains("private const float PickerPreviewX = 310f;", raw, StringComparison.Ordinal);
            Assert.Contains("private const float PickerPreviewW = 390f;", raw, StringComparison.Ordinal);
        }
    }
}
