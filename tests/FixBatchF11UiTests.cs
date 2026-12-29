using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // F11（12 项修复堆叠链第六）：伤害拆散 UI（类型下拉+百分比输入）／武器造型写侧可写形式+读侧归一
    //   ／外放 schema 可写枚举／按钮改名「保存到本地」「提交服务器」／模板本地/服务器标签与删除权限。
    //   规则用例：百分比换算与越界红、合计拦保存、DamageTypeOptions 11 种、造型 WritableOf 往返、
    //             存量坏卡读侧归一（不写盘）、来源三态与可删矩阵、目录/Workbench 移除。
    //   源码锁：面板/写侧/导出器/删除路径逐点钉住。
    // ============================================================================================
    public class FixBatchF11UiTests
    {
        // ---------------- A. 百分比 ↔ 小数换算 / 校验 ----------------

        [Theory]
        [InlineData("50", "0.5")]
        [InlineData("33.3", "0.333")]
        [InlineData("100", "1")]
        [InlineData("12.5", "0.125")]
        [InlineData("0.5", "0.005")]
        [InlineData(" 25 ", "0.25")]
        public void A_PercentToRatio_ConvertsAndTrims(string pct, string expectedRatio)
        {
            string ratio;
            string error;
            Assert.True(ForgePanelLayerNav.TryCompositionRatioFromPercent(pct, out ratio, out error), error);
            Assert.Equal(expectedRatio, ratio);
        }

        [Theory]
        [InlineData("abc", "数字")]
        [InlineData("-1", "0~100")]
        [InlineData("101", "0~100")]
        [InlineData("0", "大于 0")]
        [InlineData("", "请填写")]
        [InlineData("NaN", "数字")]
        public void A_PercentToRatio_RejectsBadInputsWithChineseError(string pct, string errorPart)
        {
            string ratio;
            string error;
            Assert.False(ForgePanelLayerNav.TryCompositionRatioFromPercent(pct, out ratio, out error));
            Assert.Null(ratio);
            Assert.Contains(errorPart, error);
        }

        [Theory]
        [InlineData("0.5", "50")]
        [InlineData("0.333", "33.3")]
        [InlineData("1", "100")]
        [InlineData("0.125", "12.5")]
        public void A_RatioToPercent_FormatsWithoutTrailingZeros(string ratio, string expectedPct)
        {
            Assert.Equal(expectedPct, ForgePanelLayerNav.CompositionPercentText(ratio));
        }

        [Fact]
        public void A_RatioToPercent_BadRatioReturnsEmpty()
        {
            Assert.Equal("", ForgePanelLayerNav.CompositionPercentText("abc"));
            Assert.Equal("", ForgePanelLayerNav.CompositionPercentText(""));
        }

        [Fact]
        public void A_SplitSegment_AndBuildSegment_RoundTrip()
        {
            string type;
            string ratio;
            Assert.True(ForgePanelLayerNav.TrySplitCompositionSegment(" fire@0.5 ", out type, out ratio));
            Assert.Equal("fire", type);
            Assert.Equal("0.5", ratio);
            Assert.False(ForgePanelLayerNav.TrySplitCompositionSegment("fire", out type, out ratio));
            Assert.False(ForgePanelLayerNav.TrySplitCompositionSegment("fire@", out type, out ratio));

            string seg;
            string err;
            Assert.True(ForgePanelLayerNav.TryBuildCompositionSegment("fire", "50", out seg, out err));
            Assert.Equal("fire@0.5", seg);
            Assert.True(ForgePanelLayerNav.TryBuildCompositionSegment("chop", "33.3", out seg, out err));
            Assert.Equal("chop@0.333", seg);
            Assert.True(ForgePanelLayerNav.TryBuildCompositionSegment("damage", "100", out seg, out err));
            Assert.Equal("damage@1", seg);
            Assert.True(ForgePanelLayerNav.TryBuildCompositionSegment("FIRE", "25", out seg, out err));
            Assert.Equal("fire@0.25", seg);
            // 两空 = 空槽（删段）
            Assert.True(ForgePanelLayerNav.TryBuildCompositionSegment("", "", out seg, out err));
            Assert.Equal("", seg);
            // 半成品 / 非法 = 红字不写
            Assert.False(ForgePanelLayerNav.TryBuildCompositionSegment("fire", "", out seg, out err));
            Assert.Contains("请填写", err);
            Assert.False(ForgePanelLayerNav.TryBuildCompositionSegment("", "50", out seg, out err));
            Assert.Contains("请选择", err);
            Assert.False(ForgePanelLayerNav.TryBuildCompositionSegment("holy", "50", out seg, out err));
            Assert.Contains("未知", err);
            Assert.False(ForgePanelLayerNav.TryBuildCompositionSegment("fire", "150", out seg, out err));
            Assert.Contains("0~100", err);
        }

        [Fact]
        public void A_CompositionSumOk_MatchesSumText()
        {
            Assert.True(ForgePanelLayerNav.CompositionSumOk("fire@0.5+slash@0.5"));
            Assert.False(ForgePanelLayerNav.CompositionSumOk("fire@0.5+slash@0.3"));
            Assert.False(ForgePanelLayerNav.CompositionSumOk(""));
            // 容差 ±0.001（与 CompositionSumText 同判据）
            Assert.True(ForgePanelLayerNav.CompositionSumOk("fire@0.9995"));
            Assert.False(ForgePanelLayerNav.CompositionSumOk("fire@0.998"));
        }

        // ---------------- B. 合计≠100% 拦保存（CompositionSaveBlockReason） ----------------

        [Fact]
        public void B_SaveBlockReason_FlagsNonHundredDamageAndDotBlocks()
        {
            SkillDefV3 ok = DefWithComposition(SkillPayloadKind.Damage, "fire@0.5+slash@0.5");
            Assert.Null(ForgePanelLayerNav.CompositionSaveBlockReason(ok));

            SkillDefV3 bad = DefWithComposition(SkillPayloadKind.Damage, "fire@0.5+slash@0.3");
            string reason = ForgePanelLayerNav.CompositionSaveBlockReason(bad);
            Assert.NotNull(reason);
            Assert.Contains("第 1 个效果块", reason);
            Assert.Contains("100%", reason);

            SkillDefV3 badDot = DefWithComposition(SkillPayloadKind.Dot, "fire@1.5");
            Assert.NotNull(ForgePanelLayerNav.CompositionSaveBlockReason(badDot));

            SkillDefV3 empty = DefWithComposition(SkillPayloadKind.Damage, "");
            Assert.Null(ForgePanelLayerNav.CompositionSaveBlockReason(empty));
            Assert.Null(ForgePanelLayerNav.CompositionSaveBlockReason(null));
        }

        // ---------------- C. 下拉选项 11 种（单源 DamageTypeOptions） ----------------

        [Fact]
        public void C_DamageTypeOptions_HasElevenIncludingChopAndDamage()
        {
            var options = ForgeFieldMetaTable.DamageTypeOptions();
            Assert.Equal(11, options.Length);
            var wires = options.Select(o => o.Wire).ToArray();
            Assert.Contains("chop", wires);
            Assert.Contains("damage", wires);
            // 与组成解析合法集完全一致（10 词表 + 无属性 damage）
            foreach (var w in wires) Assert.True(SkillDamageComposition.IsKnownType(w), w);
            Assert.Equal(wires.Length, wires.Distinct(StringComparer.Ordinal).Count());
            foreach (var o in options)
            {
                Assert.False(string.IsNullOrEmpty(o.Label), o.Wire + " 缺中文标签");
                Assert.NotEqual(o.Wire, o.Label);
            }
        }

        // ---------------- D. 造型写侧可写形式 + 读侧归一（存量坏卡不改写） ----------------

        [Fact]
        public void D_WeaponShape_WriteStoresWritableForm_AndRoundTrips()
        {
            var entry = SkillVanillaWeaponCatalog.Entries.First(e => !string.Equals(e.Prefab, SkillVanillaWeaponCatalog.WritableOf(e.Prefab), StringComparison.Ordinal));
            string writable = SkillVanillaWeaponCatalog.WritableOf(entry.Prefab);
            Assert.NotEqual(entry.Prefab, writable);

            SkillDefV3 def = ProjectileDef();
            Assert.True(ForgePanelLayerMap.TryWriteProjectileShape(def, ForgeShapeCatalog.KindWeapon, entry.Prefab)); // 传 PascalCase 精确名也能写
            string stored = def.DeliveryParams[SkillVanillaWeaponCatalog.ParamKey];
            Assert.Equal(writable, stored);
            Assert.True(SkillParamSyntax.IsIdentifier(stored)); // 可过语法层（旧 bug：精确名判红必改小写）
            string canonical;
            Assert.True(SkillVanillaWeaponCatalog.TryNormalize(stored, out canonical));
            Assert.Equal(entry.Prefab, canonical);

            string kind;
            string wire;
            Assert.True(ForgePanelLayerMap.TryReadProjectileShapeParts(def, out kind, out wire));
            Assert.Equal(ForgeShapeCatalog.KindWeapon, kind);
            Assert.Equal(writable, wire);
            Assert.True(ForgePanelLayerMap.ShapeWireBelongsToKind(kind, wire));
        }

        [Fact]
        public void D_ProjectileShape_MixedCasePrefab_WriteStoresLowercase()
        {
            var entry = SkillVanillaProjectileCatalog.Entries.First(e => !string.Equals(e.Prefab, e.Prefab.ToLowerInvariant(), StringComparison.Ordinal));
            string writable = SkillVanillaProjectileCatalog.WritableOf(entry.Prefab);
            SkillDefV3 def = ProjectileDef();
            Assert.True(ForgePanelLayerMap.TryWriteProjectileShape(def, ForgeShapeCatalog.KindVanilla, entry.Prefab));
            Assert.Equal(writable, def.DeliveryParams[SkillVanillaProjectileCatalog.ParamKey]);
            Assert.True(SkillParamSyntax.IsIdentifier(writable));
            string kind;
            string wire;
            Assert.True(ForgePanelLayerMap.TryReadProjectileShapeParts(def, out kind, out wire));
            Assert.Equal(ForgeShapeCatalog.KindVanilla, kind);
            Assert.Equal(writable, wire);
        }

        [Fact]
        public void D_LegacyBadCard_ReadNormalizesForDisplay_ButDoesNotRewriteStoredValue()
        {
            SkillDefV3 def = ProjectileDef();
            def.DeliveryParams[SkillVanillaWeaponCatalog.ParamKey] = "AxeGold"; // 存量坏卡：精确名落盘
            string kind;
            string wire;
            Assert.True(ForgePanelLayerMap.TryReadProjectileShapeParts(def, out kind, out wire));
            Assert.Equal(ForgeShapeCatalog.KindWeapon, kind);
            Assert.Equal("axe_gold", wire); // 显示/高亮归一
            Assert.True(ForgePanelLayerMap.ShapeWireBelongsToKind(kind, wire));
            Assert.Equal("AxeGold", def.DeliveryParams[SkillVanillaWeaponCatalog.ParamKey]); // 存盘坏值不自动改写

            SkillDefV3 bad = ProjectileDef();
            bad.DeliveryParams[SkillVanillaWeaponCatalog.ParamKey] = "no_such_prefab";
            Assert.True(ForgePanelLayerMap.TryReadProjectileShapeParts(bad, out kind, out wire));
            Assert.Equal("no_such_prefab", wire); // 认不出的值原样回显（不吞）
        }

        [Fact]
        public void D_SourceLocks_WritableOfWriteSide_AndSchemaWritableEnums()
        {
            string map = Src("src/Core/ForgePanelLayerMap.cs");
            string body = SourceLockKit.ExtractMethodBody(map, "public static bool TryWriteProjectileShape(");
            Assert.Contains("SkillVanillaWeaponCatalog.WritableOf(canonical)", body);
            Assert.Contains("SkillVanillaProjectileCatalog.WritableOf(canonical)", body);
            Assert.DoesNotContain("DeliveryParams[SkillVanillaWeaponCatalog.ParamKey] = canonical;", body);
            Assert.DoesNotContain("DeliveryParams[SkillVanillaProjectileCatalog.ParamKey] = canonical;", body);
            Assert.Contains("NormalizeShapeWireForDisplay(ForgeShapeCatalog.KindWeapon, weaponPrefab)", map);
            Assert.Contains("NormalizeShapeWireForDisplay(ForgeShapeCatalog.KindVanilla, prefab)", map);

            string exporter = Src("src/Core/SkillSchemaExporter.cs");
            Assert.Contains("new EnumSource(\"projectile_prefab\", () => SkillVanillaProjectileCatalog.ParamOptions)", exporter);
            Assert.Contains("new EnumSource(\"weapon_prefab\", () => SkillVanillaWeaponCatalog.ParamOptions)", exporter);

            // 外放 schema 实际产物：可写形式，不含精确名
            string schema = SkillSchemaExporter.BuildSchemaJson();
            string weapons = SkillVanillaWeaponCatalog.WritableOf("AxeGold");
            Assert.Equal("axe_gold", weapons);
            Assert.Contains("\"axe_gold\"", schema);
            Assert.DoesNotContain("\"AxeGold\"", schema);
            Assert.Contains("\"staff_frostorbs_projectile\"", schema);
            Assert.DoesNotContain("\"staff_FrostOrbs_projectile\"", schema);
        }

        // ---------------- E. 模板来源标签与删除权限规则 ----------------

        private static SkillTemplate Tmpl(string id, string skillId, SkillTemplateSource source)
        {
            return new SkillTemplate
            {
                Id = id,
                Source = source,
                Definition = new SkillDefV3 { SkillId = skillId, Name = id }
            };
        }

        [Fact]
        public void E_OriginRules_ThreeStates_AndDeleteMatrix()
        {
            var local = Tmpl("TMPL_custom_1", "dd_custom_1", SkillTemplateSource.SaveAs);
            var baseline = Tmpl("TMPL_W01_A01a", "W01_A01a", SkillTemplateSource.Baseline);

            Assert.Equal(SkillTemplateOrigin.Local, SkillTemplateOriginRules.Resolve(local, false));
            Assert.Equal(SkillTemplateOrigin.Server, SkillTemplateOriginRules.Resolve(local, true)); // 服务器注册表优先
            Assert.Equal(SkillTemplateOrigin.Builtin, SkillTemplateOriginRules.Resolve(baseline, false));
            Assert.Equal(SkillTemplateOrigin.Server, SkillTemplateOriginRules.Resolve(baseline, true));

            Assert.Equal("本地", SkillTemplateOriginRules.Label(SkillTemplateOrigin.Local));
            Assert.Equal("服务器", SkillTemplateOriginRules.Label(SkillTemplateOrigin.Server));
            Assert.Equal("内置", SkillTemplateOriginRules.Label(SkillTemplateOrigin.Builtin));
            Assert.Equal("【本地】", SkillTemplateOriginRules.RowTag(SkillTemplateOrigin.Local));
            Assert.Equal("【服务器】", SkillTemplateOriginRules.RowTag(SkillTemplateOrigin.Server));

            // 删除按钮：内置隐藏；本地可点；服务器显示但置灰＋提示
            Assert.False(SkillTemplateOriginRules.ShowsDeleteButton(SkillTemplateOrigin.Builtin));
            Assert.True(SkillTemplateOriginRules.ShowsDeleteButton(SkillTemplateOrigin.Local));
            Assert.True(SkillTemplateOriginRules.ShowsDeleteButton(SkillTemplateOrigin.Server));
            Assert.True(SkillTemplateOriginRules.CanDeleteByPlayer(SkillTemplateOrigin.Local));
            Assert.False(SkillTemplateOriginRules.CanDeleteByPlayer(SkillTemplateOrigin.Server));
            Assert.False(SkillTemplateOriginRules.CanDeleteByPlayer(SkillTemplateOrigin.Builtin));
            Assert.Equal("删除", SkillTemplateOriginRules.DeleteButtonLabel(SkillTemplateOrigin.Local));
            Assert.Equal("仅房主可删", SkillTemplateOriginRules.DeleteButtonLabel(SkillTemplateOrigin.Server));
            Assert.Contains("技能库治理", SkillTemplateOriginRules.DeleteHint(SkillTemplateOrigin.Server));
            Assert.Contains("房主", SkillTemplateOriginRules.DeleteHint(SkillTemplateOrigin.Server));
            Assert.Contains("本地", SkillTemplateOriginRules.DeleteHint(SkillTemplateOrigin.Local));
        }

        [Fact]
        public void E_Catalog_Remove_AndWorkbench_RemoveTemplate_ClearsSelection()
        {
            var a = Tmpl("TMPL_a", "dd_custom_a", SkillTemplateSource.SaveAs);
            var b = Tmpl("TMPL_b", "dd_custom_b", SkillTemplateSource.SaveAs);
            var wb = new SkillForgeWorkbench(new[] { a, b });
            Assert.NotNull(wb.Select("TMPL_a"));
            Assert.True(wb.RemoveTemplate("TMPL_a"));
            Assert.Null(wb.Selected);
            Assert.Null(wb.EditorDefinition);
            Assert.Single(wb.Templates);
            Assert.Equal("TMPL_b", wb.Templates[0].Id);
            Assert.False(wb.RemoveTemplate("TMPL_a")); // 已删即未命中
            Assert.False(wb.RemoveTemplate(""));
        }

        [Fact]
        public void E_TemplateFileDelete_RejectsInvalidTemplateId()
        {
            Assert.False(SkillForgeTemplateFile.Delete("C:/definitely-not-used-dir", "BAD_NO_PREFIX"));
            Assert.False(SkillForgeTemplateFile.Delete("C:/definitely-not-used-dir", ""));
        }

        // ---------------- F. 面板源码锁（拆散 UI / 保存闸 / 改名文案 / 来源标签与自删） ----------------

        [Fact]
        public void F_Panel_CompositionRow_DropdownPercentErrorAndSumColor()
        {
            string panel = Src("src/SkillForgePanel.cs");
            string body = SourceLockKit.ExtractMethodBody(panel, "private static void BuildCompositionRow(");
            Assert.Contains("ForgeFieldMetaTable.DamageTypeOptions()", body);              // 11 种单源
            Assert.Contains("OpenEnumDropdown(", body);                                     // 类型真下拉
            Assert.Contains("ForgePanelLayerNav.TrySplitCompositionSegment(value, out segType, out segRatio)", body);
            Assert.Contains("ForgePanelLayerNav.TryBuildCompositionSegment(", body);
            Assert.Contains("SetRowError(row, err ?? \"比例非法\")", body);                 // 越界/非数字红字
            Assert.Contains("row.Input.text = pctNow;", body);                              // 回弹旧值
            Assert.Contains("ForgePanelLayerNav.CompositionSumOk(raw)", body);              // 合计行分色
            Assert.Contains("DdUiKit.NativePalette.Good : DdUiKit.NativePalette.WarnText", body);
            // 存储文法不变：仍写 type@ratio 小数（ComposeComposition 单源）
            Assert.Contains("ForgePanelLayerNav.ComposeComposition(parts)", body);
        }

        [Fact]
        public void F_Panel_SaveGates_BlockNonHundredComposition()
        {
            string panel = Src("src/SkillForgePanel.cs");
            string saveAs = SourceLockKit.ExtractMethodBody(panel, "private static void OnSaveAs(");
            string saveLib = SourceLockKit.ExtractMethodBody(panel, "private static void OnSaveToLibrary(");
            string rebuild = SourceLockKit.ExtractMethodBody(panel, "private static void RebuildLint(");
            Assert.Contains("ForgePanelLayerNav.CompositionSaveBlockReason(def)", saveAs);
            Assert.Contains("ForgePanelLayerNav.CompositionSaveBlockReason(def)", saveLib);
            Assert.Contains("保存被拦截：", saveAs);
            Assert.Contains("保存被拦截：", saveLib);
            Assert.Contains("ForgePanelLayerNav.CompositionSaveBlockReason(def)", rebuild);
            // 仍是双闸：lint CanSave 拦截留在拆散闸之前
            int lintAt = saveAs.IndexOf("if (!report.CanSave)", StringComparison.Ordinal);
            int compAt = saveAs.IndexOf("CompositionSaveBlockReason(def)", StringComparison.Ordinal);
            Assert.True(lintAt >= 0 && compAt > lintAt, "拆散保存闸须排在 lint 红闸之后");
        }

        [Fact]
        public void F_Panel_TemplateOriginTag_AndLocalDeleteOnly()
        {
            string panel = Src("src/SkillForgePanel.cs");
            string build = SourceLockKit.ExtractMethodBody(panel, "private static PreviewRow BuildPreviewRow(RectTransform content, string name, SkillTemplate template)");
            Assert.Contains("SkillRegistrySyncRuntime.IsInServerRegistry(originSkillId)", build);
            Assert.Contains("SkillTemplateOriginRules.Resolve(template, inServerRegistry)", build);
            Assert.Contains("SkillTemplateOriginRules.RowTag(origin)", build);              // 左栏每项来源标签
            Assert.Contains("SkillTemplateOriginRules.ShowsDeleteButton(origin)", build);
            Assert.Contains("SkillTemplateOriginRules.CanDeleteByPlayer(origin)", build);
            Assert.Contains("deleteBtn.interactable = canDelete;", build);                 // 云端不可删=置灰
            // 2026-12-19 配色语义统一（尘拍方案 A）：不可点外观已由工坊动作按钮工厂 ForgeTab 统一接管
            // （可点 = 深炭底+金框；不可点 = 浅灰玻璃底+无框+淡灰字），不再调旧的 SetDisabledLookDim。
            Assert.Contains("ForgeTab(row.Root, \"DeleteBtn\",", build);
            // 注：build 是原文（未剔注释），本判断须先剥注释——否则注释里提到的旧入口名会假阳。
            Assert.DoesNotContain("SetDisabledLookDim", SourceLockKit.StripComments(build));
            Assert.Contains("OnDeleteTemplate(deleteId)", build);
            // 既有独特技只读标记不丢
            Assert.Contains("\"【独特技·只读】\"", build);

            string del = SourceLockKit.ExtractMethodBody(panel, "private static void OnDeleteTemplate(");
            Assert.Contains("SkillTemplateOriginRules.CanDeleteByPlayer(origin)", del);
            Assert.Contains("SkillRegistrySyncRuntime.IsInServerRegistry(skillId)", del);
            Assert.Contains("SkillForgeLibraryStore.Delete(skillId)", del);                // 本地副本删除走本地库 store
            Assert.Contains("SkillForgeTemplateStore.Delete(id)", del);
            Assert.Contains("s_workbench.RemoveTemplate(id)", del);
            Assert.Contains("SkillTemplateOriginRules.DeleteHint(origin)", del);           // 不可删提示
            // 二次确认（同治理面板先例）
            Assert.Contains("s_templateDeleteConfirmId", del);

            string store = Src("src/SkillForgeTemplateStore.cs");
            Assert.Contains("public static bool Delete(string templateId)", store);
            Assert.Contains("SkillForgeTemplateFile.Delete(dir, templateId)", store);
            string file = Src("src/Core/SkillForgeTemplateFile.cs");
            Assert.Contains("public static bool Delete(string dir, string templateId)", file);
            Assert.Contains("SkillTemplateRules.IsValidTemplateId(templateId)", file);

            string runtime = Src("src/SkillRegistrySyncRuntime.cs");
            Assert.Contains("public static bool IsInServerRegistry(string skillId)", runtime);
            Assert.Contains("s_session.ServerManifest", runtime);
        }

        [Fact]
        public void F_Panel_RenamedButtons_AndLayoutLocksUpdated()
        {
            string panel = Src("src/SkillForgePanel.cs");
            Assert.Contains("ForgeTab(s_panelRoot, \"SaveAsBtn\", \"保存到本地\",", panel);
            Assert.Contains("ForgeTab(s_panelRoot, \"SaveBtn\", \"提交服务器\",", panel);
            Assert.DoesNotContain("ForgeTab(s_panelRoot, \"SaveAsBtn\", \"另存\",", panel);
            Assert.DoesNotContain("ForgeTab(s_panelRoot, \"SaveBtn\", \"保存到库\",", panel);
        }

        // ---------------- helpers ----------------

        private static SkillDefV3 DefWithComposition(SkillPayloadKind kind, string raw)
        {
            var def = new SkillDefV3 { SkillId = "TMPL_unit", Kind = SkillDefKind.Active };
            var p = new SkillDefPayloadV3 { Kind = kind };
            if (!string.IsNullOrEmpty(raw)) p.Params["composition"] = raw;
            def.Payloads.Add(p);
            return def;
        }

        private static SkillDefV3 ProjectileDef()
        {
            return new SkillDefV3
            {
                SkillId = "TMPL_unit",
                Kind = SkillDefKind.Active,
                Delivery = SkillDelivery.Projectile,
                DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal)
            };
        }

        private static string Src(string rel, [CallerFilePath] string thisFile = null)
        {
            DirectoryInfo dir = new FileInfo(thisFile).Directory;
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DouluoDalu.csproj")))
                dir = dir.Parent;
            Assert.True(dir != null, "找不到仓库根（DouluoDalu.csproj）");
            return File.ReadAllText(Path.Combine(dir.FullName, rel.Replace('/', Path.DirectorySeparatorChar)));
        }
    }
}
