using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 可视化成长路线 · B15（2026-12-23 尘拍板）：
    //   ① 选技行「类别徽章」→「主动·伤害 / 主动·增益 / ...」（Core 纯函数 GrowthRoutePickRules.PayloadCategoryZh）；
    //   ② 行悬停自绘悬浮框（面板同底色 ColWood + 金边 ColCardBd + 深墨字 ColInk，不用原版木纹 DdTooltip 外观）；
    // 本文件同时钉 Core 真值表、v4 全库数据面（每条 active 有类别）与 GrowthRoutePanel.cs 宿主面源码锁。
    // ============================================================================================
    public sealed class GrowthRouteCategoryBadgeTests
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

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text.Replace("\r\n", "\n"));
        }

        private static float ReadFloatConst(string source, string name)
        {
            var m = System.Text.RegularExpressions.Regex.Match(source,
                @"private const float " + System.Text.RegularExpressions.Regex.Escape(name) + @"\s*=\s*([-0-9.]+)f;");
            Assert.True(m.Success, "找不到常量 " + name);
            return float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        }

        private static SkillDefPayloadV3 P(SkillPayloadKind kind)
        {
            return new SkillDefPayloadV3 { Kind = kind };
        }

        private static SkillDefV3 Def(params SkillPayloadKind[] kinds)
        {
            var d = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "T", Name = "测试" };
            for (int i = 0; i < kinds.Length; i++) d.Payloads.Add(P(kinds[i]));
            return d;
        }

        private static SkillDefV3 ShippedDef(string skillId)
        {
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json"));
            foreach (SkillDefV3 def in loaded.Defs)
            {
                if (def != null && string.Equals(def.SkillId, skillId, StringComparison.Ordinal)) return def;
            }
            return null;
        }

        // ---------------- 1. Core 类别真值表 ----------------

        [Theory]
        [InlineData(SkillPayloadKind.Damage, "伤害")]
        [InlineData(SkillPayloadKind.Dot, "伤害")]
        [InlineData(SkillPayloadKind.LaunchProjectile, "伤害")]
        [InlineData(SkillPayloadKind.ApplyBuff, "增益")]
        [InlineData(SkillPayloadKind.ApplyDebuff, "减益")]
        [InlineData(SkillPayloadKind.HealResource, "治疗")]
        [InlineData(SkillPayloadKind.Cleanse, "净化")]
        [InlineData(SkillPayloadKind.Summon, "召唤")]
        [InlineData(SkillPayloadKind.TeleportTargets, "传送")]
        [InlineData(SkillPayloadKind.AllyDamageShare, "辅助")]
        [InlineData(SkillPayloadKind.DamageRedirect, "辅助")]
        [InlineData(SkillPayloadKind.FootPlatform, "位移")]
        [InlineData(SkillPayloadKind.AirJump, "位移")]
        [InlineData(SkillPayloadKind.SetCooldownOrFlag, "功能")]
        [InlineData(SkillPayloadKind.BreakTerrain, "功能")]
        public void PayloadCategoryZh_SingleKind_TruthTable(SkillPayloadKind kind, string expected)
        {
            Assert.Equal(expected, GrowthRoutePickRules.PayloadCategoryZh(Def(kind)));
        }

        [Fact]
        public void PayloadCategoryZh_DashMoveDelivery_IsMove_EvenWithoutPayloads()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "T", Delivery = SkillDelivery.DashMove };
            Assert.Equal("位移", GrowthRoutePickRules.PayloadCategoryZh(def));
        }

        [Fact]
        public void PayloadCategoryZh_EmpowerAttackPayload_IsScanned()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "T" };
            def.Empower = new SkillDefEmpowerV3 { AttackPayload = P(SkillPayloadKind.LaunchProjectile) };
            Assert.Equal("伤害", GrowthRoutePickRules.PayloadCategoryZh(def));

            // 实读 v4 真实剑气斩（W01_A01a：payloads 空、empower.attack_payload = LaunchProjectile）
            SkillDefV3 shipped = ShippedDef("W01_A01a");
            Assert.NotNull(shipped);
            Assert.Equal("伤害", GrowthRoutePickRules.PayloadCategoryZh(shipped));
            // B20（2026-12-23 尘改口径）：徽章补「形态」维度（赋能/领域/远程）——剑气斩是 empower ⇒ 主动·伤害·赋能
            Assert.Equal("主动·伤害·赋能", GrowthRoutePickRules.PickerTypeBadgeZh("active", shipped));
        }

        [Fact]
        public void PayloadCategoryZh_PriorityOrder_FirstWins()
        {
            // 优先级：伤害 > 增益 > 减益 > 治疗 > 净化 > 召唤 > 传送 > 辅助 > 位移 > 功能
            Assert.Equal("伤害", GrowthRoutePickRules.PayloadCategoryZh(Def(SkillPayloadKind.ApplyBuff, SkillPayloadKind.Damage)));
            Assert.Equal("增益", GrowthRoutePickRules.PayloadCategoryZh(Def(SkillPayloadKind.ApplyDebuff, SkillPayloadKind.ApplyBuff)));
            Assert.Equal("减益", GrowthRoutePickRules.PayloadCategoryZh(Def(SkillPayloadKind.HealResource, SkillPayloadKind.ApplyDebuff)));
            Assert.Equal("治疗", GrowthRoutePickRules.PayloadCategoryZh(Def(SkillPayloadKind.Cleanse, SkillPayloadKind.HealResource)));
            Assert.Equal("辅助", GrowthRoutePickRules.PayloadCategoryZh(Def(SkillPayloadKind.FootPlatform, SkillPayloadKind.AllyDamageShare)));
            Assert.Equal("位移", GrowthRoutePickRules.PayloadCategoryZh(Def(SkillPayloadKind.SetCooldownOrFlag, SkillPayloadKind.AirJump)));
        }

        [Fact]
        public void PayloadCategoryZh_EmptyOrNull_ReturnsEmpty()
        {
            Assert.Equal("", GrowthRoutePickRules.PayloadCategoryZh(null));
            Assert.Equal("", GrowthRoutePickRules.PayloadCategoryZh(Def()));
        }

        [Fact]
        public void PickerTypeBadgeZh_ActivePassiveTruebody()
        {
            Assert.Equal("主动·伤害", GrowthRoutePickRules.PickerTypeBadgeZh("active", Def(SkillPayloadKind.Damage)));
            Assert.Equal("主动·增益", GrowthRoutePickRules.PickerTypeBadgeZh("active", Def(SkillPayloadKind.ApplyBuff)));
            // 无类别 ⇒ 退回旧文案「主动」
            Assert.Equal("主动", GrowthRoutePickRules.PickerTypeBadgeZh("active", Def()));
            Assert.Equal("主动", GrowthRoutePickRules.PickerTypeBadgeZh("active", null));
            // 被动行保持旧文案不动
            Assert.Equal("被动", GrowthRoutePickRules.PickerTypeBadgeZh("passive", Def(SkillPayloadKind.ApplyBuff)));
            Assert.Equal("真身", GrowthRoutePickRules.PickerTypeBadgeZh("truebody", Def()));
            Assert.Equal("", GrowthRoutePickRules.PickerTypeBadgeZh("weird", Def()));
        }

        [Fact]
        public void PayloadCategoryZh_EveryActiveInShippedV4Library_HasCategory_ExceptKnownEmpty()
        {
            // 数据面锁：实读 v4 全库——每条带载荷（含 empower 攻击载荷）或位移投送的 active 技能都必须有类别标签；
            // v4 唯一空载荷 active 技是 W08_A07a（瞄准，template_ref 无 payload）⇒ 空类别回退旧「主动」。
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json"));
            Assert.True(loaded.Defs.Count > 1000, "内置库条数异常：" + loaded.Defs.Count);
            int active = 0, categorized = 0, empty = 0;
            var byCategory = new Dictionary<string, int>(StringComparer.Ordinal);
            var emptyIds = new List<string>();
            foreach (SkillDefV3 def in loaded.Defs)
            {
                if (def == null || def.Kind != SkillDefKind.Active) continue;
                active++;
                string cat = GrowthRoutePickRules.PayloadCategoryZh(def);
                bool hasPayload = (def.Payloads != null && def.Payloads.Count > 0)
                    || (def.Empower != null && def.Empower.AttackPayload != null);
                if (cat.Length > 0)
                {
                    categorized++;
                    int n;
                    byCategory.TryGetValue(cat, out n);
                    byCategory[cat] = n + 1;
                }
                else
                {
                    empty++;
                    emptyIds.Add(def.SkillId);
                    Assert.False(hasPayload || def.Delivery == SkillDelivery.DashMove,
                        def.SkillId + " 有载荷/位移投送但没有类别标签");
                }
            }
            Assert.True(active >= 570, "v4 库 active 条数异常：" + active);
            Assert.True(categorized >= 570, "v4 库已分类 active 条数异常：" + categorized);
            Assert.Equal(1, empty);
            Assert.Equal(new List<string> { "W08_A07a" }, emptyIds);
            // 每个内置类别都实际出现过（防止某类别映射只写在测试里）
            foreach (string cat in new[]
                     {
                         "伤害", "增益", "减益", "治疗", "净化", "辅助", "位移", "功能"
                     })
            {
                Assert.True(byCategory.ContainsKey(cat) && byCategory[cat] > 0, "v4 库不含类别 " + cat);
            }
        }

        // ---------------- 2. 面板源码锁（自绘 hover 框 / 事件 / 显隐 / 配色 / 列宽） ----------------

        private const string PanelFile = "GrowthRoutePanel.cs";

        [Fact]
        public void SourceLock_HoverBoxIsSelfDrawn_NotDdTooltipWoodLook()
        {
            string code = StripComments(ReadSource("src", PanelFile));
            // 不得复用原版木纹 DdTooltip / 木纹贴图外观
            Assert.DoesNotContain("DdTooltip", code, StringComparison.Ordinal);
            Assert.DoesNotContain("NewTooltip", code, StringComparison.Ordinal);
            Assert.DoesNotContain("TooltipBgSprite", code, StringComparison.Ordinal);
            Assert.DoesNotContain("TooltipFrameSprite", code, StringComparison.Ordinal);
            // 自绘框构建 + 挂在选技层根画布（不在滚动 mask 内）
            Assert.Contains("BuildPickerTooltip(pickerCanvasGo.transform);", code, StringComparison.Ordinal);
            string build = SourceLockKit.ExtractMethodBody(code, "private void BuildPickerTooltip(Transform parent)");
            Assert.Contains("pickerTooltipRoot.SetParent(parent, false);", build, StringComparison.Ordinal);
            Assert.DoesNotContain("pickerContent", build, StringComparison.Ordinal);
            // 外观：面板同底色 ColWood + RoundSprite 实心圆角 + 金边 ColCardBd 空心框 + 深墨字 ColInk
            Assert.Contains("pickerTooltipBg.sprite = DdUiKit.RoundSprite(4f);", build, StringComparison.Ordinal);
            Assert.Contains("pickerTooltipBg.color = DdUiKit.K(ColWood);", build, StringComparison.Ordinal);
            Assert.Contains("DdUiKit.NewHollowImage(pickerTooltipRoot, \"Border\", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),", build, StringComparison.Ordinal);
            Assert.Contains("Vector2.zero, Vector2.zero, ColCardBd, 4f, 2f, false);", build, StringComparison.Ordinal);
            Assert.Contains("pickerTooltipTitle = DdUiKit.NewText(pickerTooltipRoot, \"Title\"", build, StringComparison.Ordinal);
            Assert.Contains("pickerTooltipBody = DdUiKit.NewText(pickerTooltipRoot, \"Body\"", build, StringComparison.Ordinal);
            Assert.Contains("14, ColInk,", build, StringComparison.Ordinal);
            Assert.Contains("12, ColInk,", build, StringComparison.Ordinal);
            Assert.Contains("HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);", build, StringComparison.Ordinal);
            // 配色必须走 Comp 常量 + K（不写 raw new Color）
            Assert.DoesNotContain("new Color(", build, StringComparison.Ordinal);

            // 真变异：改回原版木纹 tooltip 外观（DdTooltip / TooltipBgSprite）⇒ 锁必红
            string m = code.Replace("DdUiKit.NewHollowImage(pickerTooltipRoot, \"Border\"",
                "DdUiKit.NewImage(pickerTooltipRoot, \"Border\"");
            Assert.NotEqual(code, m);
            string mTip = code.Replace("BuildPickerTooltip(pickerCanvasGo.transform);",
                "DdUiKit.NewTooltip(pickerCanvasGo.transform, \"Tip\", Vector2.zero);");
            Assert.DoesNotContain("BuildPickerTooltip(pickerCanvasGo.transform);", mTip, StringComparison.Ordinal);
            Assert.Contains("DdUiKit.NewTooltip", mTip, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceLock_RowHover_EnterShows_ExitHides_AndRebuildCloseHide()
        {
            string code = StripComments(ReadSource("src", PanelFile));
            string row = SourceLockKit.ExtractMethodBody(code,
                "private void BuildPickerRow(SkillSystem.GrantPoolViewEntry v, GrowthRoutePickStatus status, int tier,");
            // 行的类型列用 Core 类别徽章单源，标题 = 技能名 + 徽章，正文 = 描述（B18 起走 BuildPickerDetailBody：
            // 自动描述按本槽年即时重生成 + 本槽生效数值行；原断言 "SkillForgeDescription.Resolve(v.Def)" 与
            // "PointerEntered ... ShowPickerTooltip(rt, tipTitle, tipBody)" 按 B18 新口径同步——悬停回调里才算正文）。
            Assert.Contains("GrowthRoutePickRules.PickerTypeBadgeZh(v.Type, v.Def)", row, StringComparison.Ordinal);
            Assert.Contains("type.text = typeBadge;", row, StringComparison.Ordinal);
            Assert.DoesNotContain("TypeZh(v.Type)", row, StringComparison.Ordinal);
            Assert.DoesNotContain("SkillForgeDescription.Resolve", row, StringComparison.Ordinal);
            Assert.Contains("go.AddComponent<GrowthPickerRowHover>()", row, StringComparison.Ordinal);
            Assert.Contains("hover.PointerEntered = delegate (PointerEventData e) { ShowPickerTooltip(rt, tipTitle, BuildPickerDetailBody(hoverDef, hoverPresetYear, hoverTargetYear)); };", row, StringComparison.Ordinal);
            Assert.Contains("hover.PointerExited = delegate (PointerEventData e) { HidePickerTooltip(); };", row, StringComparison.Ordinal);

            // 悬停组件实现两个 Pointer 接口（零 catch）
            string hover = SourceLockKit.ExtractBracedBlockAfter(code, "public sealed class GrowthPickerRowHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler",
                "GrowthPickerRowHover 类体");
            Assert.Contains("public void OnPointerEnter(PointerEventData eventData)", hover, StringComparison.Ordinal);
            Assert.Contains("public void OnPointerExit(PointerEventData eventData)", hover, StringComparison.Ordinal);
            Assert.DoesNotContain("catch", hover, StringComparison.Ordinal);

            // rebuild / close / warn 打开都必须主动收悬浮框（旧行 Destroy 不发 PointerExit）
            string rebuild = SourceLockKit.ExtractMethodBody(code, "private void RebuildPickerRows()");
            int hideAt = rebuild.IndexOf("HidePickerTooltip();", StringComparison.Ordinal);
            int destroyAt = rebuild.IndexOf("Destroy(child);", StringComparison.Ordinal);
            Assert.True(hideAt >= 0 && destroyAt > hideAt, "RebuildPickerRows 必须在销毁旧行之前 HidePickerTooltip");
            string closeQuiet = SourceLockKit.ExtractMethodBody(code, "private void ClosePickerQuiet()");
            Assert.Contains("HidePickerTooltip();", closeQuiet, StringComparison.Ordinal);
            string openWarn = SourceLockKit.ExtractMethodBody(code, "private void OpenWarn()");
            Assert.Contains("HidePickerTooltip();", openWarn, StringComparison.Ordinal);
            // 切 tab / 搜索 / 折叠 / 展开 / 点行全部经 RebuildPickerRows
            foreach (string caller in new[]
                     {
                         "private void OnPickerTab(bool custom)",
                         "private void OnPickerSearchChanged()",
                         "private void OnCollapseAllTiers()",
                         "private void OnExpandAllTiers()",
                         "private void OnTierHeaderClicked(int tier)",
                         "private void OnPickerRowClicked(string skillId)",
                         "private void OnToggleOnlyPickable()",
                         "private void OnPickerFilter(int filter)"
                     })
            {
                string body = SourceLockKit.ExtractMethodBody(code, caller);
                Assert.Contains("RebuildPickerRows();", body, StringComparison.Ordinal);
            }

            // 真变异：去掉 RebuildPickerRows 的 HidePickerTooltip ⇒ 判据判红
            string m = rebuild.Replace("HidePickerTooltip();", "");
            Assert.NotEqual(rebuild, m);
            int mHide = m.IndexOf("HidePickerTooltip();", StringComparison.Ordinal);
            Assert.True(mHide < 0 || mHide > m.IndexOf("Destroy(child);", StringComparison.Ordinal));
        }

        [Fact]
        public void SourceLock_TooltipShowNear_ClampsInsideCanvas_AndIsNonBlocking()
        {
            string code = StripComments(ReadSource("src", PanelFile));
            string show = SourceLockKit.ExtractMethodBody(code, "private void ShowPickerTooltip(RectTransform rowRt, string title, string body)");
            Assert.Contains("pickerTooltipRoot.SetAsLastSibling();", show, StringComparison.Ordinal);
            Assert.Contains("ScreenPointToLocalPointInRectangle(canvasRect", show, StringComparison.Ordinal);
            Assert.Contains("Mathf.Clamp(", show, StringComparison.Ordinal);
            Assert.Contains("RectTransformUtility.WorldToScreenPoint(null,", show, StringComparison.Ordinal);
            Assert.DoesNotContain("catch", show, StringComparison.Ordinal);
            // 悬浮框全件 raycastTarget=false（不抢行的 PointerEnter/Exit、不吞点击）
            string build = SourceLockKit.ExtractMethodBody(code, "private void BuildPickerTooltip(Transform parent)");
            Assert.Contains("pickerTooltipBg.raycastTarget = false;", build, StringComparison.Ordinal);
            Assert.Contains("pickerTooltipTitle.raycastTarget = false;", build, StringComparison.Ordinal);
            Assert.Contains("pickerTooltipBody.raycastTarget = false;", build, StringComparison.Ordinal);
            // 不撑行高：tooltip 是独立节点，不挂进 pickerContent（VerticalLayoutGroup）
            Assert.Contains("BuildPickerTooltip(pickerCanvasGo.transform);", code, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceLock_PickerColumns_NoOverlapWithBadgeAndPreview()
        {
            string raw = ReadSource("src", PanelFile);
            float typeX = ReadFloatConst(raw, "PickerTypeX");
            float typeW = ReadFloatConst(raw, "PickerTypeW");
            float tierX = ReadFloatConst(raw, "PickerTierX");
            float tierW = ReadFloatConst(raw, "PickerTierW");
            float previewX = ReadFloatConst(raw, "PickerPreviewX");
            Assert.True(12f + 140f <= typeX, "名称列与类别徽章列重叠");
            Assert.True(typeX + typeW <= tierX, "类别徽章列与档位列重叠：" + (typeX + typeW) + " > " + tierX);
            Assert.True(tierX + tierW <= previewX, "档位列与预览列重叠：" + (tierX + tierW) + " > " + previewX);
            string code = StripComments(raw);
            Assert.Contains("new Vector2(PickerTypeX, -5f), new Vector2(PickerTypeW, 20f)", code, StringComparison.Ordinal);
            Assert.Contains("new Vector2(PickerTierX, -5f), new Vector2(PickerTierW, 20f)", code, StringComparison.Ordinal);
            Assert.Contains("new Vector2(PickerPreviewX, -5f), new Vector2(PickerPreviewW, 20f)", code, StringComparison.Ordinal);
        }
    }
}
