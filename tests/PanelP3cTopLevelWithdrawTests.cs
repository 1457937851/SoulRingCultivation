using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 批 C P3c（2026-12-11 面板单档化·收官结构片）结构锁。
    //
    // 本片干的是「把 P3a/P3b 留下的最后两块旧面拆掉」：
    //   ① 撤顶层：`s_selectedCard == null ⇒ 75 键平铺` 这条路径整块删除，默认态/收起态一律回基础卡（裁决①a）；
    //   ② 撤专家 raw：旧字典编辑器（效果块 / 瞄准 / 投送三套）整簇删除，只剩 meta 五层渲染器一条路；
    //   ③ interval 补 meta 行（引导×投射物齐射间隔，万剑归宗弹速命脉，批 B2 计价后暴露）；
    //   ④ spread 撤行（零载体假控件）；
    //   ⑤ ExtraKeysSummary 改口「保留中只读」（撤了旧编辑器还说「可改」就是谎话）；
    //   ⑥ chance/icd 主动侧诚实闸门（无读者 ⇒ 不暴露，禁假控件）。
    //
    // 本类只读源码文本 + Core 静态表，无进程级静态账本 ⇒ 不挂 [Collection]。
    // ============================================================================================
    public sealed class PanelP3cTopLevelWithdrawTests
    {
        // ---------------- ① 撤顶层：默认基础卡 + 无平铺路径 ----------------

        [Fact]
        public void P3c_TopLevelListWithdrawn_DefaultCardIsCommon()
        {
            string panel = ReadPanel();
            // 默认态 = 基础卡（初值，不是 null）
            Assert.Contains("private static SkillForgeCardKind? s_selectedCard = SkillForgeCardKind.Common;", panel);
            // 面板里**不存在**「无卡」态：任何复位/收起都必须落回基础卡
            Assert.DoesNotContain("s_selectedCard = null", panel);
            Assert.DoesNotContain("(SkillForgeCardKind?)null", panel);
            // 顶层收集路径与它的探针整块删除（P3a/P3b 留的两处残留一并清）
            Assert.DoesNotContain("CollectTopLevel(", panel);
            Assert.DoesNotContain("ProbeTopLevelListShown", panel);
            Assert.DoesNotContain("SkillForgeFieldLayering.SingleTier", panel);
        }

        [Fact]
        public void P3c_NoOrphanKeys_EveryTopLevelFieldHasAHome()
        {
            // 撤顶层最怕的不是编译错，是**参数面静默消失**：75 键逐键必须有家（单源 SkillForgeFieldHomes）。
            List<string> orphans = SkillForgeFieldHomes.UnassignedOf(SkillDefFieldMetaTable.TopLevelFieldNames);
            Assert.Empty(orphans);
            // 顶层编辑器值类退役（空表 = 0 条）：19 门已分完（5 归卡 + 13 撤面）
            Assert.Empty(SkillForgeFieldHomes.TopLevelEditors);
            // 5 归卡（编辑面在卡上）
            Assert.Equal(SkillForgeFieldHome.CardTrigger, SkillForgeFieldHomes.HomeOf("channel"));
            Assert.Equal(SkillForgeFieldHome.CardTrigger, SkillForgeFieldHomes.HomeOf("empower"));
            Assert.Equal(SkillForgeFieldHome.CardPayload, SkillForgeFieldHomes.HomeOf("finisher_window"));
            Assert.Equal(SkillForgeFieldHome.CardPayload, SkillForgeFieldHomes.HomeOf("control_dr"));
            Assert.Equal(SkillForgeFieldHome.CardDelivery, SkillForgeFieldHomes.HomeOf("toggle"));
            // 13 假功能：撤编辑面（机制仍活，删除归退役批）
            string[] withdrawn =
            {
                "gate", "year_scale", "slot_replace", "true_body_variant", "environment", "interrupt_matrix",
                "segments", "modifiers", "combo_window", "cast_queue", "resource_convert", "empty_cast", "passive_link"
            };
            for (int i = 0; i < withdrawn.Length; i++)
            {
                Assert.Equal(SkillForgeFieldHome.HiddenRetired, SkillForgeFieldHomes.HomeOf(withdrawn[i]));
            }
            // 身份/演出组承接（A2 无孤儿的静态判据仍在）
            Assert.Equal(SkillForgeFieldHome.IdentityGroup, SkillForgeFieldHomes.HomeOf("name"));
            Assert.Equal(SkillForgeFieldHome.IdentityGroup, SkillForgeFieldHomes.HomeOf("weapon_filter"));
            Assert.Equal(SkillForgeFieldHome.PresentationGroup, SkillForgeFieldHomes.HomeOf("anim_spec"));
            Assert.Equal(SkillForgeFieldHome.PresentationGroup, SkillForgeFieldHomes.HomeOf("volume"));
            // 被动容器三键（撤顶层前只有平铺列表有行）的家
            Assert.Equal(SkillForgeFieldHome.CardPassive, SkillForgeFieldHomes.HomeOf("mode"));
            Assert.Equal(SkillForgeFieldHome.CardPassive, SkillForgeFieldHomes.HomeOf("chance"));
            Assert.Equal(SkillForgeFieldHome.CardPassive, SkillForgeFieldHomes.HomeOf("icd"));
            // 面板侧：被动卡真的渲了这三行（否则「有家」是纸面话）
            Assert.Contains("BuildPassiveContainerRows(s_paramScroll.content, def);", ReadPanel());
        }

        // ---------------- ② 撤专家 raw：旧字典编辑器整簇消失 ----------------

        [Fact]
        public void P3c_ExpertRawWithdrawn_OnlyMetaRendererRemains()
        {
            string panel = ReadPanel();
            string[] retired =
            {
                "BuildPayloadEditor", "BuildPayloadScaleRow", "BuildPayloadParamRow",
                "BuildStageParamEditor", "BuildDictParamRow", "BuildLifetimeHybridRow",
                "UsesLegacyLayerEditor", "BuildAddKeyValueRow",
            };
            for (int i = 0; i < retired.Length; i++)
            {
                Assert.DoesNotContain("private static void " + retired[i] + "(", panel);
                Assert.DoesNotContain("private static bool " + retired[i] + "(", panel);
                Assert.DoesNotContain("SkillForgeTier", panel);
            }
            // 两条 meta 渲染路径都在（效果块卡 / 瞄准投送卡）
            Assert.Contains("BuildPayloadMetaEditor(s_paramScroll.content, def, s_selectedPayloadIndex);", panel);
            Assert.Contains("BuildMetaLayerEditor(s_paramScroll.content, def, metaLayer);", panel);
            // 上弹层旧参数行 / 任意键添加路径的残留一律不得复活（写未计价键 = 白给权力）
            Assert.DoesNotContain("TryAddPayloadParam", panel);
            Assert.DoesNotContain("TryAddParamDictEntry", panel);
            Assert.DoesNotContain("AddRowEnumValue", panel);
        }

        [Fact]
        public void P3c_FiveSpecialBlocks_ReadOnlyViaCard()
        {
            // 5 特殊机制块只读：种类判定单源 + 面板给只读提示 + 禁改 kind
            string kinds = ReadSource("src", "Core", "ForgePanelLayerNav.cs");
            Assert.Contains("SpecialPayloadBlockKind", kinds);
            string panel = ReadPanel();
            string body = SourceLockKit.ExtractMethodBody(panel, "private static void BuildPayloadMetaEditor(RectTransform content, SkillDefV3 def, int index)");
            Assert.Contains("ForgePanelLayerNav.SpecialPayloadBlockKind(def, index)", body);
            Assert.Contains("EffectSpecialBlock", body);
            // 只读分支在种类行之前 return（禁把特殊块当普通块改 kind）
            int specialAt = body.IndexOf("SpecialPayloadBlockKind", StringComparison.Ordinal);
            int kindRowAt = body.IndexOf("BuildEffectKindRow(", StringComparison.Ordinal);
            Assert.True(specialAt >= 0 && kindRowAt > specialAt, "特殊块只读分支必须在种类行之前");
            // 4 种属新保留边界需在导航层可判定（set_cooldown_or_flag / break_terrain / foot_platform / air_jump）
            string[] kept = { "set_cooldown_or_flag", "break_terrain", "foot_platform", "air_jump" };
            for (int i = 0; i < kept.Length; i++)
            {
                Assert.Contains(kept[i], ReadSource("src", "Core", "SkillV2Enums.cs"));
            }
        }

        // ---------------- ③ interval meta（万剑归宗弹速可配） ----------------

        [Fact]
        public void P3c_Interval_MetaRowAndBinding_ConfigurableForChannelProjectile()
        {
            ForgeFieldMeta meta = Find("delivery.projectile", "interval");
            Assert.NotNull(meta);
            Assert.Equal(ForgeControlKind.Slider, meta.Control);
            Assert.Equal("0.5", meta.Default);   // = SkillChannelCarrierRules.ChannelTickDefaultSeconds
            Assert.Equal("delivery.common.kind = projectile && trigger.kind = channel_hold", meta.VisibleWhen);

            ForgeLayerBinding binding = ForgePanelLayerMap.Find("delivery.projectile", "interval");
            Assert.NotNull(binding);
            Assert.Equal(ForgeV3Slot.DeliveryParam, binding.Slot);
            Assert.Equal("delivery_params.interval", binding.Path);

            // 读写闭环：写一次再读回（官方 delivery_params.interval，不是第二套键）
            var def = new SkillDefV3 { SkillId = "CUST_P3C", Name = "齐射测", Delivery = SkillDelivery.Projectile };
            def.DeliveryParams["channel_hold"] = "1";
            def.DeliveryParams["duration"] = "6";
            Assert.True(ForgePanelLayerMap.TryWrite(def, "delivery.projectile", "interval", "0.25"));
            string back;
            Assert.True(ForgePanelLayerMap.TryRead(def, "delivery.projectile", "interval", out back));
            Assert.Equal("0.25", back);
            // 引导×投射物视图里确实露出来（非引导/其它载体不露）
            Assert.Contains("interval", FieldNames(def));
            def.DeliveryParams.Remove("channel_hold");
            Assert.DoesNotContain("interval", FieldNames(def));

            // 数据面兑现点：库里两行 interval=0.5（万剑归宗），0 数据改动（本片不动库）
            string json = ReadSource("data", "skill_baseline_v4.json");
            Assert.Equal(2, CountOf(json, "\"interval\":0.5"));

            // 计价前提（批 B2）：产分读同一个键
            Assert.Contains("SanitizeNonNegative(ParseNumber(Get(def.DeliveryParams, \"interval\")))",
                ReadSource("src", "Core", "SkillForgeIntegralRules.cs"));
        }

        // ---------------- ④ spread 撤行 ----------------

        [Fact]
        public void P3c_SpreadWithdrawn_NoFakeControlLeft()
        {
            Assert.Null(Find("delivery.projectile", "spread"));
            Assert.Null(ForgePanelLayerMap.Find("delivery.projectile", "spread"));
            Assert.DoesNotContain("spread", ForgePanelLayerNav.NoSlotFields);
            // S5b（2026-12-17）：trigger_point 已接线 ⇒ NoSlot 2 → 1（只余 return_window）
            Assert.Single(ForgePanelLayerNav.NoSlotFields);
            // 该层仍 14 行（P3c 13 行 + D22/F10 charge_release 1 行），且 projectile 层无任何「无落点假控件」
            Assert.Equal(14, ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerDeliveryProjectile).Count);
            // R4a 翻面：`spread_deg` 已随 CSV 改写真删 ⇒ 语法白名单也不再收（本片当时只撤编辑面，真删归 R4）
            Assert.DoesNotContain("spread_deg", SkillParamRules.DeliveryParamKeys);
            Assert.Contains("pattern", SkillParamRules.DeliveryParamKeys);
        }

        // ---------------- ⑤ ExtraKeysSummary 文案：同批改口 ----------------

        [Fact]
        public void P3c_ExtraKeysSummary_SaysReadOnly_NotExpertEditor()
        {
            string panel = ReadPanel();
            // 两处提示行（瞄准/投送字典外键、效果块外键）。
            // fix 批 2 · D-11：投送子层那份（MetaSubExtraHint）删除 —— 投送各子层共用同一个 delivery_params 字典、
            // 且「是否额外键」判据跨全部 delivery 子层 ⇒ 两份清单文本恒等，同卡渲两行是纯冗余（3 → 2）。
            Assert.Equal(2, CountOf(panel, "额外参数（保留中只读，面板不可改）："));
            // 旧话术必须绝迹（撤了旧编辑器还说「专家档旧编辑器可改」= 谎话）
            Assert.DoesNotContain("专家档旧编辑器", panel);
            Assert.DoesNotContain("专家档", panel);
            // 写侧也确实不碰这些键：ExtraKeysSummary 只读清单的注释仍是「写侧永不触碰」
            Assert.Contains("写侧永不触碰", ReadSource("src", "Core", "ForgePanelLayerNav.cs"));
        }

        // ---------------- ⑥ chance/icd：主动侧诚实闸门（B10 施工前实读核） ----------------

        // ---------------- ⑦ 计数锁终值（独立复算，禁信自报） ----------------

        [Fact]
        public void P3c_CountLocks_FinalValues()
        {
            // meta：131（P3b 129 − spread 1 + interval 1；D22/F10 charge_release +1；zone-follow follow_caster +1）
            // 被动条件细化批（passive-condition-tiering）：passive.include_self +1 ⇒ 132
            Assert.Equal(132, ForgeFieldMetaTable.All.Count);
            // 分层和式独立复算 = 总数（不靠单值）
            int sum = 0;
            IReadOnlyList<string> layers = ForgeFieldMetaTable.LayerNames;
            for (int i = 0; i < layers.Count; i++) sum += ForgeFieldMetaTable.ForLayer(layers[i]).Count;
            Assert.Equal(132, sum);
            // 绑定 133（P3b 130 − spread 1 + interval 1；D22/F10 charge_release +1；zone-follow follow_caster +1；include_self +1）
            // / metaBacked 132 / 表外 1（dmg_scale 主旋钮）
            Assert.Equal(133, ForgePanelLayerMap.Bindings.Count);
            int metaBacked = 0, unmapped = 0;
            for (int i = 0; i < ForgePanelLayerMap.Bindings.Count; i++)
            {
                ForgeLayerBinding b = ForgePanelLayerMap.Bindings[i];
                if (b.MetaBacked) metaBacked++;
                if (b.Slot == ForgeV3Slot.Unmapped) unmapped++;
            }
            Assert.Equal(132, metaBacked);
            Assert.Equal(2, unmapped);   // boost_total / return_window（trigger_point 已接线；spread 已撤行）
            // 层闭集 20；projectile 14 / zone 9（P3b toggle；zone-follow follow_caster）
            Assert.Equal(20, new HashSet<string>(layers, StringComparer.Ordinal).Count);
            Assert.Equal(14, ForgeFieldMetaTable.ForLayer("delivery.projectile").Count);
            Assert.Equal(9, ForgeFieldMetaTable.ForLayer("delivery.zone").Count);
            // WithValue 条件行 75（spread 的 when 撤掉、interval 复用 guide_orbit 同一句 ⇒ 计数不变；
            // D22/F10 charge_release 复用 channel_hold 同一句 ⇒ 74 → 75）
            // 区域跟随恢复批（zone-follow）：follow_caster 新 when 表达式 ⇒ 75 → 76
            // 被动条件细化批（passive-condition-tiering）：include_self 新 when `trigger = ally_aura` ⇒ 76 → 77
            int conditioned = 0;
            for (int i = 0; i < ForgeFieldMetaTable.All.Count; i++)
            {
                if (ForgeFieldMetaTable.All[i].VisibleWhen != null) conditioned++;
            }
            Assert.Equal(77, conditioned);
            // 归属表：撤编辑面 = 7 死字段 + 13 假功能 = 20（删机制/数据归退役批）
            Assert.Equal(20, SkillForgeFieldHomes.HiddenOrRetired.Count);
        }

        // ---------------- helpers ----------------

        private static ForgeFieldMeta Find(string layer, string field)
        {
            IReadOnlyList<ForgeFieldMeta> rows = ForgeFieldMetaTable.ForLayer(layer);
            for (int i = 0; i < rows.Count; i++)
            {
                if (string.Equals(rows[i].Field, field, StringComparison.Ordinal)) return rows[i];
            }
            return null;
        }

        private static List<string> FieldNames(SkillDefV3 def)
        {
            List<ForgeFieldMeta> rows = ForgePanelLayerNav.FieldsOf(def, ForgeFieldMetaTable.LayerDeliveryProjectile);
            var names = new List<string>();
            for (int i = 0; i < rows.Count; i++) names.Add(rows[i].Field);
            return names;
        }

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

        private static int CountOf(string haystack, string needle)
        {
            int n = 0, i = 0;
            while ((i = haystack.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
