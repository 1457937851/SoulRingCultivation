using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// fix 批 4 · D-09 commit 1（甲案：五类字典槽缺键回退改空 + 占位明说缺省）。
    /// <para>三条钉死：① <see cref="SkillForgeMetaDisplay.IsDictSlot"/> 只认五类字典槽
    /// （TargetParam / DeliveryParam / PayloadParam / ZoneRadiusPriority / PassiveCondition），
    /// 根层键 / 派生槽 / 复合槽 / 无落点一律 false（它们缺键时运行期按缺省生效，回填不算撒谎）；
    /// ② 占位文案单源 <see cref="SkillForgeMetaDisplay.MissingPlaceholder"/>：有缺省「缺省 X（未设置）」，无缺省「未设置」；
    /// ③ 面板三处回退点（BuildMetaFieldRow / AttachMetaInputCommit / OpenMetaEnumDropdown）**同判**，
    /// 且 Toggle 行例外（审察 B-3：blink_pierce def:"1" 空回退会显示假「关」）。</para>
    /// </summary>
    public sealed class FixBatch4D09MetaDisplayLockTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Src(params string[] parts)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(parts))).Replace("\r\n", "\n");
        }

        /// <summary>剥注释但**保留字符串字面量**的面板源码（断言靶面里有 "" 这类字面量，不能走 Code 版）。</summary>
        private static string Panel()
        {
            return SourceLockKit.StripComments(Src("src", "SkillForgePanel.cs"));
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        // ============================================================================================
        // 一、纯函数：IsDictSlot 真值表（全枚举逐个核，不抽样）
        // ============================================================================================

        [Fact]
        public void IsDictSlot_TruthTable_ExactlyTheFiveDictSlots()
        {
            // 五类字典槽 = true
            Assert.True(SkillForgeMetaDisplay.IsDictSlot(Binding(ForgeV3Slot.TargetParam)));
            Assert.True(SkillForgeMetaDisplay.IsDictSlot(Binding(ForgeV3Slot.DeliveryParam)));
            Assert.True(SkillForgeMetaDisplay.IsDictSlot(Binding(ForgeV3Slot.PayloadParam)));
            Assert.True(SkillForgeMetaDisplay.IsDictSlot(Binding(ForgeV3Slot.ZoneRadiusPriority)));
            Assert.True(SkillForgeMetaDisplay.IsDictSlot(Binding(ForgeV3Slot.PassiveCondition)));

            // 其余槽一律 false（靠全枚举扫描保证「将来新增槽默认不漏判成字典槽」）
            Array values = Enum.GetValues(typeof(ForgeV3Slot));
            for (int i = 0; i < values.Length; i++)
            {
                ForgeV3Slot slot = (ForgeV3Slot)values.GetValue(i);
                bool expected = slot == ForgeV3Slot.TargetParam
                                || slot == ForgeV3Slot.DeliveryParam
                                || slot == ForgeV3Slot.PayloadParam
                                || slot == ForgeV3Slot.ZoneRadiusPriority
                                || slot == ForgeV3Slot.PassiveCondition;
                Assert.Equal(expected, SkillForgeMetaDisplay.IsDictSlot(Binding(slot)));
            }

            // 无绑定（Find 返回 null）⇒ false（未登记的键按老逻辑走）
            Assert.False(SkillForgeMetaDisplay.IsDictSlot(null));
        }

        [Fact]
        public void IsDictSlot_OnRealBindings_RootStaysFalse_DictStaysTrue()
        {
            // 真实绑定表（不是手工构造）：根层 cd 不是字典槽；delivery.zone.duration 是。
            ForgeLayerBinding cd = ForgePanelLayerMap.Find(ForgeFieldMetaTable.LayerCommon, "cd");
            Assert.NotNull(cd);
            Assert.Equal(ForgeV3Slot.RootNumber, cd.Slot);
            Assert.False(SkillForgeMetaDisplay.IsDictSlot(cd));

            ForgeLayerBinding zoneDuration = ForgePanelLayerMap.Find(ForgeFieldMetaTable.LayerDeliveryZone, "duration");
            Assert.NotNull(zoneDuration);
            Assert.Equal(ForgeV3Slot.DeliveryParam, zoneDuration.Slot);
            Assert.True(SkillForgeMetaDisplay.IsDictSlot(zoneDuration));

            // 复合槽（projectile 造型）不是字典槽：它的写侧是成对写，缺键语义不同。
            ForgeLayerBinding shape = ForgePanelLayerMap.Find(ForgeFieldMetaTable.LayerDeliveryProjectile, "shape_kind");
            Assert.NotNull(shape);
            Assert.Equal(ForgeV3Slot.CompositeProjectileShape, shape.Slot);
            Assert.False(SkillForgeMetaDisplay.IsDictSlot(shape));
        }

        // ============================================================================================
        // 二、纯函数：占位文案（有 / 无缺省两例，禁字面漂移）
        // ============================================================================================

        [Fact]
        public void MissingPlaceholder_WithAndWithoutDefault()
        {
            ForgeFieldMeta withDefault = new ForgeFieldMeta(ForgeFieldMetaTable.LayerDeliveryZone, "duration",
                "持续时间", ForgeControlKind.Slider, "8", 0f, 60f, "秒");
            Assert.Equal("缺省 8（未设置）", SkillForgeMetaDisplay.MissingPlaceholder(withDefault));

            ForgeFieldMeta noDefault = new ForgeFieldMeta(ForgeFieldMetaTable.LayerTarget, "include_players",
                "含玩家", ForgeControlKind.Toggle);
            Assert.Equal("未设置", SkillForgeMetaDisplay.MissingPlaceholder(noDefault));

            Assert.Equal("未设置", SkillForgeMetaDisplay.MissingPlaceholder(null));
            // 常量单源：整句 = 前缀 + 缺省值 + 后缀（改任一段，面板文案与这里同时变）
            Assert.Equal(SkillForgeMetaDisplay.MissingPrefixWord + "8" + SkillForgeMetaDisplay.MissingSuffix,
                SkillForgeMetaDisplay.MissingPlaceholder(withDefault));
        }

        // ============================================================================================
        // 三、面板接线（源码锁：三处回退点同判 + Toggle 例外 + 占位接线）
        // ============================================================================================

        [Fact]
        public void BuildMetaFieldRow_DictSlotFallbackIsEmpty_ToggleKeepsDefault()
        {
            string panel = Panel();
            string body = SourceLockKit.ExtractMethodBody(panel, "private static void BuildMetaFieldRow(");
            // 字典槽判定 + 空串回退（旧的无条件回填被替掉：meta.Default 在方法体里只剩这一处）
            Assert.Contains("SkillForgeMetaDisplay.IsDictSlot(binding)", body);
            Assert.Contains("dictSlot ? \"\" : meta.Default", body);
            Assert.Equal(1, CountOf(body, "meta.Default"));
            // B-3：Toggle 控件行不走空回退
            Assert.Contains("meta.Control != ForgeControlKind.Toggle", body);
            // 占位接线：字典槽用单源占位，非字典槽维持范围提示
            Assert.Contains("dictSlot ? SkillForgeMetaDisplay.MissingPlaceholder(meta) : MetaRangeHint(meta)", body);
        }

        [Fact]
        public void AttachMetaInputCommit_UsesSameJudgment()
        {
            string panel = Panel();
            string body = SourceLockKit.ExtractMethodBody(panel, "private static void AttachMetaInputCommit(");
            Assert.Contains("SkillForgeMetaDisplay.IsDictSlot(", body);
            Assert.Contains("dictSlot ? \"\" : meta.Default", body);
            Assert.Equal(1, CountOf(body, "meta.Default"));
        }

        [Fact]
        public void OpenMetaEnumDropdown_UsesSameJudgment()
        {
            string panel = Panel();
            string body = SourceLockKit.ExtractMethodBody(panel, "private static void OpenMetaEnumDropdown(");
            Assert.Contains("SkillForgeMetaDisplay.IsDictSlot(", body);
            Assert.Contains("? \"\" : meta.Default", body);
            Assert.Equal(1, CountOf(body, "meta.Default"));
        }

        [Fact]
        public void OnMetaToggleCycle_KeepsDefaultFallback_AsB3Exception()
        {
            // Toggle 行保留回填（有效态语义）：这条锁专门防「顺手统一」把 B-3 例外改掉。
            string panel = Panel();
            string body = SourceLockKit.ExtractMethodBody(panel, "private static void OnMetaToggleCycle(");
            Assert.Contains("current = meta.Default ?? \"\";", body);
            Assert.DoesNotContain("IsDictSlot(", body);   // 负锁只圈本方法体（单点判定处），不是全面板
        }

        private static ForgeLayerBinding Binding(ForgeV3Slot slot)
        {
            return new ForgeLayerBinding("layer", "field", slot, "key", true, "");
        }
    }
}
