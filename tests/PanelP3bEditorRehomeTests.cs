using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 批 C P3b「19 编辑器归位 + 56 锚逐区段处置 + toggle 单源 + animloop 连带假绿解」锁面
    //
    // 为什么单独建文件：本片的判据是「编辑面撤了、机制还在」「区段谓词从顶层列表改判到卡视图」两件事，
    // 原 19 编辑器各自的源码文本锁（ComboWindow/FinisherWindow/ResourceConvert/Toggle/CastQueue
    // EditorTests 与 EditorControlsTests 的 *Dispatch* 系列）锁的是**已删除的编辑器源码**——按规格 B2
    // 同批退役，其「功能仍在」的语义由本文件统一承接（禁留「语义留」三字了事）。
    //
    // 真源纪律：词表/键名一律取 Core 常量（SkillParamRules / ForgeFieldMetaTable / UiProbeCatalog），
    // 面板侧只做**源码存在性**断言（签名字面 / 分派字面 / 谓词字面），不重算任何业务判据。
    // ============================================================================================
    public class PanelP3bEditorRehomeTests
    {
        // ---------------- 一、13 假功能：只撤 UI 编辑面，机制代码 13/13 活（红线） ----------------

        // ---------------- 二、19 编辑器三档处置：退 3 / 废弃 13 / 保留 3 归卡 ----------------

        [Fact]
        public void P3b_NineteenEditors_RehomedTable()
        {
            string panel = ReadPanel();

            // ① 退 3 重复（撤旧顶层编辑器，功能由卡片版承载）。
            Assert.DoesNotContain("private static void BuildChannelEditor(", panel);
            Assert.DoesNotContain("private static void BuildEmpowerEditor(", panel);
            Assert.DoesNotContain("private static void BuildFinisherWindowEditor(", panel);
            // 卡片版承载面：触发层 channel_hold/empower 行 + 效果块伤害 execute/hp_threshold 行。
            List<ForgeFieldMeta> trigger = ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerTrigger);
            Assert.Contains(trigger, m => m.Field == "duration" && m.VisibleWhen == "kind = channel_hold");
            Assert.Contains(trigger, m => m.Field == "window_type" && m.VisibleWhen == "kind = empower");
            List<ForgeFieldMeta> damage = ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerEffectDamage);
            Assert.Contains(damage, m => m.Field == "execute");
            Assert.Contains(damage, m => m.Field == "hp_threshold");

            // ② 保留 3 归各卡。
            //   control_dr → 效果块卡（首块渲一次）
            Assert.Contains("private static void BuildControlDrEditor(RectTransform content, SkillDefV3 def)", panel);
            Assert.Contains("if (index == 0) BuildControlDrEditor(content, def);", panel);
            //   passive_effects / passive_condition → 被动卡动态行（旧顶层文本行退）
            Assert.DoesNotContain("PassiveDict_", panel);
            Assert.Contains("BuildPassiveEffectRows", panel);
            //   toggle → 投送卡 zone 子层（见下一个测试）
            Assert.DoesNotContain("private static void BuildToggleEditor(", panel);
        }

        // ---------------- 三、toggle 单源：官方同一 delivery_params.toggle_origin ----------------

        [Fact]
        public void P3b_ToggleZoneRow_SingleSource_OfficialToggleOrigin()
        {
            // ① 键名单源 = SkillParamRules.ToggleOriginParamKey（禁第二套开关键）。
            Assert.Equal("toggle_origin", SkillParamRules.ToggleOriginParamKey);

            // ② meta 面：delivery.zone 层有两条 Toggle 行（toggle_origin + 区域跟随恢复批 follow_caster），
            // 本测试只钉 toggle_origin 行，且只在 persistent_zone 可见。
            List<ForgeFieldMeta> zone = ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerDeliveryZone);
            ForgeFieldMeta toggle = zone.Single(m => m.Field == SkillParamRules.ToggleOriginParamKey);
            Assert.Equal(ForgeControlKind.Toggle, toggle.Control);
            Assert.Equal("delivery.common.kind = persistent_zone", toggle.VisibleWhen);
            Assert.Equal(9, zone.Count);   // zone 层 7 → 8（批 C P3b）→ 9（区域跟随恢复批 zone-follow）

            // ③ 绑定面：写官方同一个 delivery_params.toggle_origin（不是 launch/根 toggle 第二套容器）。
            ForgeLayerBinding b = ForgePanelLayerMap.Find(ForgeFieldMetaTable.LayerDeliveryZone, SkillParamRules.ToggleOriginParamKey);
            Assert.NotNull(b);
            Assert.Equal(ForgeV3Slot.DeliveryParam, b.Slot);
            Assert.Equal(SkillParamRules.ToggleOriginParamKey, b.Key);

            // ④ 写侧值域：开 = 字面 "1"；关 = **删键**（IsFlagOn 只认 "1"，留 "0" 是死值）；其它值拒。
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "p3b_toggle_probe", Delivery = SkillDelivery.PersistentZone };
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerDeliveryZone, SkillParamRules.ToggleOriginParamKey, "1"));
            Assert.Equal("1", def.DeliveryParams[SkillParamRules.ToggleOriginParamKey]);
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerDeliveryZone, SkillParamRules.ToggleOriginParamKey, "0"));
            Assert.False(def.DeliveryParams.ContainsKey(SkillParamRules.ToggleOriginParamKey));
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerDeliveryZone, SkillParamRules.ToggleOriginParamKey, "1"));
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerDeliveryZone, SkillParamRules.ToggleOriginParamKey, ""));
            Assert.False(def.DeliveryParams.ContainsKey(SkillParamRules.ToggleOriginParamKey));
            Assert.False(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerDeliveryZone, SkillParamRules.ToggleOriginParamKey, "7.5"));

            // ⑤ 读侧：有键=开（读到字面 "1"）、无键=读不到（面板按 meta 缺省 "0" 显示「关」）。
            string read;
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerDeliveryZone, SkillParamRules.ToggleOriginParamKey, "1"));
            Assert.True(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerDeliveryZone, SkillParamRules.ToggleOriginParamKey, out read));
            Assert.Equal("1", read);
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerDeliveryZone, SkillParamRules.ToggleOriginParamKey, "0"));
            Assert.False(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerDeliveryZone, SkillParamRules.ToggleOriginParamKey, out read));

            // ⑥ 归属：只在 persistent_zone 合法（硬白名单 + 软形态归属同表推导）⇒ 官方 44 开关技保编辑入口。
            Assert.True(SkillParamRules.IsDeliveryKeyAllowed(SkillDelivery.PersistentZone, SkillParamRules.ToggleOriginParamKey));
            Assert.False(SkillParamRules.IsDeliveryKeyAllowed(SkillDelivery.Projectile, SkillParamRules.ToggleOriginParamKey));
            SkillDelivery owner;
            Assert.True(SkillParamRules.TryGetDeliveryExclusiveOwner(SkillParamRules.ToggleOriginParamKey, out owner));
            Assert.Equal(SkillDelivery.PersistentZone, owner);

            // ⑦ 禁第二套：该键不得再出现在「表外只读键」清单（两个面 = 双写隐患）；面板也不得有线级第二套开关。
            Assert.DoesNotContain(ForgePanelLayerMap.VerbatimExtraKeys, k => k.Key == SkillParamRules.ToggleOriginParamKey);
            string panel = ReadPanel();
            Assert.DoesNotContain("set_flag(\"toggle\"", panel);
            Assert.DoesNotContain("delivery_params[\"toggle_origin\"]", panel);   // 面板禁绕过 TryWrite 直写字典
        }

        // ---------------- 四、56 锚逐区段处置闭环（36 退役 + 20 改判 + embedded + animloop） ----------------

        [Fact]
        public void P3b_FiftySixAnchors_SectionSettlement_NoFalseGreen()
        {
            var elements = UiProbeCatalog.Elements;

            // ① 36 锚随 13 假功能退役：这些区段在目录里一个条目都不许剩。
            string[] retiredSections =
            {
                "gate", "year", "slotreplace", "truebody", "environment", "interruptmatrix", "segment",
                "modifier", "combo", "castqueue", "resconvert", "emptycast", "passivelink", "embedded",
            };
            for (int i = 0; i < retiredSections.Length; i++)
            {
                string section = retiredSections[i];
                Assert.DoesNotContain(elements, e => e.Panel == "skillforge" && e.FeatureSection == section);
            }

            // ② 退役锚的键本身也不得残留（36 + 改判组 13 = 49 条固定条目摘除，实证抽样）。
            string[] retiredKeys =
            {
                "forge.gate.match", "forge.year.kind", "forge.channel.rir", "forge.channel.drain",
                "forge.truebody.on", "forge.slotreplace.on", "forge.segment.add", "forge.modifier.add",
                "forge.embedded.kind", "forge.embedded.delkind", "forge.combo.on", "forge.castqueue.on",
                "forge.resconvert.on", "forge.emptycast.on", "forge.passivelink.id",
                "forge.empower.repeat", "forge.empower.addattack", "forge.empower.weaponfilter",
                "forge.finisher.trigger", "forge.toggle.drainres", "forge.toggle.offpayload.add",
            };
            for (int i = 0; i < retiredKeys.Length; i++)
            {
                Assert.DoesNotContain(elements, e => e.Key == retiredKeys[i]);
            }

            // ③ 改判组保留 7 锚仍在目录，且**指向卡片 meta 行按钮**（不是恒 false 的旧顶层列表）。
            string[] keptKeys =
            {
                "forge.channel.move", "forge.channel.release", "forge.empower.on", "forge.empower.type",
                "forge.finisher.on", "forge.toggle.on", "forge.controldr.on",
            };
            for (int i = 0; i < keptKeys.Length; i++)
            {
                UiProbeElementSpec spec = elements.Single(e => e.Key == keptKeys[i]);
                Assert.Equal(UiProbePresence.FeatureGated, spec.Presence);
                Assert.False(string.IsNullOrEmpty(spec.FeatureSection), "改判锚缺区段 id：" + spec.Key);
            }

            // ④ 6 条改判锚的载体解析改到卡行（ProbeCardRowButton），谓词改到卡视图（ProbeFeatureOff）。
            string panel = ReadPanel();
            Assert.Contains("private static Button ProbeCardRowButton(string layer, string field)", panel);
            Assert.Contains("return ProbeCardRowButton(ForgeFieldMetaTable.LayerTrigger, \"move_policy\");", panel);
            Assert.Contains("return ProbeCardRowButton(ForgeFieldMetaTable.LayerTrigger, \"release_mode\");", panel);
            Assert.Contains("return ProbeCardRowButton(ForgeFieldMetaTable.LayerTrigger, \"kind\");", panel);
            Assert.Contains("return ProbeCardRowButton(ForgeFieldMetaTable.LayerTrigger, \"window_type\");", panel);
            Assert.Contains("return ProbeCardRowButton(ForgeFieldMetaTable.LayerEffectDamage, \"execute\");", panel);
            Assert.Contains("return ProbeCardRowButton(ForgeFieldMetaTable.LayerDeliveryZone, \"toggle_origin\");", panel);

            // ⑤ 判据「非恒 false」自检：谓词必须真的依赖卡视图 + def 语义（不是常量）。
            string probe = SourceLockKit.ExtractMethodBody(panel, "public static bool ProbeFeatureOff(string section)");
            Assert.Contains("case \"channel\":", probe);
            Assert.Contains("ProbeCardFieldVisible(ForgeFieldMetaTable.LayerTrigger, \"duration\")", probe);
            Assert.Contains("ProbeCardFieldVisible(ForgeFieldMetaTable.LayerTrigger, \"window_type\")", probe);
            Assert.Contains("ProbeSelectedPayloadKindIs(\"damage\")", probe);
            Assert.Contains("ProbeCardFieldVisible(ForgeFieldMetaTable.LayerDeliveryZone, \"toggle_origin\")", probe);
            Assert.Contains("case \"controldr\":", probe);
            // 13 假功能区段的 case 必须摘干净（除 phase/embedded 两个白名单死 case 外不得再有区段 case）。
            Assert.DoesNotContain("case \"gate\":", probe);
            Assert.DoesNotContain("case \"year\":", probe);
            Assert.DoesNotContain("case \"truebody\":", probe);
            Assert.DoesNotContain("case \"combo\":", probe);
            Assert.DoesNotContain("case \"resconvert\":", probe);
            Assert.DoesNotContain("case \"passivelink\":", probe);
            Assert.DoesNotContain("case \"castqueue\":", probe);
            Assert.DoesNotContain("case \"segment\":", probe);
            Assert.DoesNotContain("case \"modifier\":", probe);
            Assert.DoesNotContain("case \"environment\":", probe);
            Assert.DoesNotContain("case \"interruptmatrix\":", probe);
            Assert.DoesNotContain("case \"slotreplace\":", probe);
            Assert.DoesNotContain("case \"emptycast\":", probe);

            // ⑥ 谓词不得复用旧「顶层列表可见」判定（那正是 56 锚假绿的来源）。
            Assert.DoesNotContain("ProbeFieldSectionOpen", panel);
        }

        // ---------------- 五、animloop / animloop.area 连带假绿解 ----------------

        [Fact]
        public void P3b_AnimLoop_CardViewPredicate_NoCascadeFalseGreen()
        {
            string panel = ReadPanel();
            string body = SourceLockKit.ExtractMethodBody(panel, "private static bool ProbeAnimLoopSectionOpen");

            // anim_spec 已归基础卡演出组（P3a）⇒ 判定必须看「基础卡 + 演出组展开」，不再看顶层 anim_spec 行。
            Assert.Contains("SkillForgeParamGroup.CommonLayer", body);
            Assert.Contains("s_presentationGroupOpen", body);
            Assert.DoesNotContain("ProbeFieldSectionOpen", body);
            Assert.DoesNotContain("ProbeTopLevelListShown", body);

            // 语义条件仍在（引导闭环 + 有名动作 + 无未知 token）——改判只换视图来源，不放松判定。
            Assert.Contains("AnimLoopEditorRules.IsChanneled", body);
            Assert.Contains("PresentationResourceCatalog.FirstUnknownCastTrigger", body);
            Assert.Contains("SkillActionParser.Parse", body);

            // 扭真实创建点仍挂在 anim_spec 控件的 BuildControlRow 里（视图谓词与创建点同源，否则又是假绿）。
            Assert.Contains("control.Field == \"anim_spec\" && AnimLoopEditorRules.IsChanneled(workDef)", panel);
            Assert.Contains("case \"animloop\": return !ProbeAnimLoopSectionOpen;", panel);
            Assert.Contains("case \"animloop.area\": return !(ProbeAnimLoopSectionOpen && s_animLoopExpanded);", panel);
        }

        // ---------------- 辅助 ----------------

        private static string ReadPanel()
        {
            return SourceLockKit.StripComments(ReadSource("src", "SkillForgePanel.cs"));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
