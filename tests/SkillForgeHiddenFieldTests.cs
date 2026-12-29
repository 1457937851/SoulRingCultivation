using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 4a（2026-12-08）：撤 4 个假开关（<c>clamp_profile</c> / <c>phase_hooks</c> / <c>gcd</c> / <c>icon</c>）。
    ///
    /// 手法口径（规格 §8 P0-2 / P1-6）：**只走 UI 隐藏名单**。
    ///   · 正向锁：<see cref="SkillForgeFieldControls.CollectTopLevel"/> 输出里一律不出现这七项；
    ///   · 反向锁（防误删数据层）：meta / 中文标签 / GetValue-SetValue 访问器 / JSON 序列化 / 顶层键序全保留；
    ///   · 手法锁：隐藏必须是收集层出口的独立闸（退役批·R2b 起档位分层已整删，名单各管一义，禁串台）；
    ///   · 不是「未实装」：<see cref="SkillForgeUnimplemented.Entries"/> 保持空、四项 SurfaceOf 仍是 None。
    /// phase_hooks 走路径 A（保留方法与探针载体，只撤分派 + 摘目录条目），另有两把源码锁兜住端内陷阱。
    /// <para>批 C P1（2026-12-11 死字段清理）：名单 4 → 7，新增 <c>def_version</c>（隐藏 + 写被动容器自动抬 2）/
    /// <c>template_ref</c>（撤编辑、数据留口）/ <c>cost_item</c>（无定价口径，113 行全空）；同时删除 phase_hooks 的
    /// 死代码编辑器 + 其已失效的探针载体（目录条目片 4a 已摘 ⇒ 分支成了指向空字段的死引用）。</para>
    /// </summary>
    public sealed class SkillForgeHiddenFieldTests
    {
        private static readonly string[] Hidden =
        {
            "clamp_profile", "phase_hooks", "gcd", "icon",
            // 批 C P1 追加三项（隐藏但数据层保留）
            "def_version", "template_ref", "cost_item"
        };

        private static SkillDefV3 Def()
        {
            return new SkillDefV3
            {
                SkillId = "dd_custom_hidden_probe",
                WuhunId = "W01",
                Name = "隐藏名单探针",
                Kind = SkillDefKind.Active,
            };
        }

        // ============================================================================================
        // 一、正向：收集层的任何视图都不再产这七个字段
        // ============================================================================================

        [Fact]
        public void HiddenFields_NeverCollected_InTopLevelList()
        {
            Assert.Equal(7, SkillForgeFieldLayering.HiddenFields.Count);
            for (int h = 0; h < Hidden.Length; h++)
            {
                Assert.True(SkillForgeFieldLayering.IsHiddenInUi(Hidden[h]), "隐藏名单漏项：" + Hidden[h]);
            }
            Assert.False(SkillForgeFieldLayering.IsHiddenInUi("cd"));
            Assert.False(SkillForgeFieldLayering.IsHiddenInUi(null));

            var def = Def();
            var controls = SkillForgeFieldControls.CollectTopLevel(def, null);
            for (int i = 0; i < controls.Count; i++)
            {
                Assert.DoesNotContain(controls[i].Field, Hidden);
            }
        }

        // 批 C P3a 单档化 + 退役批·R2b：原 HiddenFields_NotAchievedByTierFilter 整测退役——
        // 它证明的是「隐藏发生在**档位过滤之后**」，而档位过滤（IsVisibleIn / SkillForgeTier）
        // 已随 vestigial 类型清一起删除，命题无对象（正面覆盖 = HiddenFields_NeverCollected_InTopLevelList）。

        // ============================================================================================
        // 二、反向：数据层一律保留（防后续误删）
        // ============================================================================================

        [Fact]
        public void HiddenFields_DataLayerFullyIntact()
        {
            Assert.Empty(SkillForgeEditing.SkillForgeUnimplemented.Entries);
            for (int h = 0; h < Hidden.Length; h++)
            {
                string field = Hidden[h];
                // 顶层键序（SkillDefV3Tests 逐位锁的那张表）仍含它
                Assert.Contains(field, SkillDefFieldMetaTable.TopLevelFieldNames);
                // 字段元数据仍在（lint 的枚举校验也靠它）
                SkillDefFieldMeta meta;
                Assert.True(SkillDefFieldMetaTable.TryGet(field, out meta), "meta 被删：" + field);
                Assert.Equal(field, meta.Field);
                // 中文标签仍在（SkillForgeFieldLabelsTests 逐键锁）
                Assert.False(string.IsNullOrEmpty(SkillForgeFieldLabels.Field(field)), "中文标签丢失：" + field);
                // 不是「未实装登记」：隐藏 ≠ 未实装
                Assert.Equal(SkillForgeEditing.SkillForgeUnimplementedSurface.None,
                    SkillForgeEditing.SkillForgeUnimplemented.SurfaceOf(field));
            }
        }

        [Fact]
        public void HiddenFields_AccessorsStillReadWrite_AndSerialize()
        {
            var def = Def();
            // icon / clamp_profile / gcd 三个标量字段：读 → 写 → 读往返
            Assert.True(SkillForgeFieldAccess.SetValue(def, "icon", "res_icon_probe"));
            Assert.Equal("res_icon_probe", SkillForgeFieldAccess.GetValue(def, "icon"));
            Assert.True(SkillForgeFieldAccess.SetValue(def, "clamp_profile", "armor"));
            Assert.Equal("armor", SkillForgeFieldAccess.GetValue(def, "clamp_profile"));
            Assert.True(SkillForgeFieldAccess.SetValue(def, "gcd", "true"));
            Assert.Equal("true", SkillForgeFieldAccess.GetValue(def, "gcd"));

            // phase_hooks：数组字段走专用访问器（增 / 读 / 删）
            Assert.True(SkillForgeEditing.AddPhaseHook(def));
            Assert.Equal(1, SkillForgeEditing.GetPhaseHookCount(def));
            Assert.True(SkillForgeEditing.RemovePhaseHook(def, 0));
            Assert.Equal(0, SkillForgeEditing.GetPhaseHookCount(def));

            // JSON 序列化仍含四个键（隐藏只动渲染层，不动存档/导出格式）
            string json = SkillDefV3Json.Serialize(def);
            for (int h = 0; h < Hidden.Length; h++)
            {
                Assert.Contains("\"" + Hidden[h] + "\"", json);
            }
        }

        // ============================================================================================
        // 三、存量数据逃生门**已整体删除**（2026-12-08 清账）
        //    旧口径（片 4a + UI 诚实度批）：隐藏字段存旧值时提示「去游戏外改定义库文件」。
        //    新口径：这四个字段改了**全都不生效**（gcd/clamp_profile/phase_hooks 零运行时消费，icon 无渲染路径）
        //    ⇒ 存量值一律**静默忽略**，任何指路都是把玩家引向死路。锁形从「提示内容」反转为「提示不存在」。
        // ============================================================================================

        [Fact]
        public void LegacyNotice_RemovedFromCore()
        {
            string core = SourceLockKit.StripComments(Src("src", "Core", "SkillForgeFieldControls.cs"));
            Assert.DoesNotContain("HiddenFieldLegacyNotice", core);
            Assert.DoesNotContain("HasLegacyValue", core);
            // 路径常量随提示一起退役（零消费后不留死常量，也不给未来留重新指路的便道）
            Assert.DoesNotContain("DefinitionLibraryRelativePath", core);
            Assert.DoesNotContain("在游戏外编辑定义库文件", core);
        }

        [Fact]
        public void LegacyNotice_NeverRenderedByPanel()
        {
            string panel = SourceLockKit.StripComments(Src("src", "SkillForgePanel.cs"));
            Assert.DoesNotContain("HiddenFieldLegacyNotice", panel);
            Assert.DoesNotContain("HiddenLegacyHint", panel);
            Assert.DoesNotContain("DefinitionLibraryRelativePath", panel);
            Assert.DoesNotContain("在游戏外编辑定义库文件", panel);
        }

        [Fact]
        public void LegacyNotice_DataLayerUntouched()
        {
            // 红线：隐藏只动 UI 层。定义库文件名真源仍在宿主（存档/读写格式一字未改）。
            string store = Src("src", "SkillForgeLibraryStore.cs");
            Assert.Contains("public const string FileName = \"com.douluodalu.skillforge.json\";", store);
        }

        // ============================================================================================
        // 四、phase_hooks 路径 A：卡已撤、只读摘要已删、编辑器仍留死代码、目录族条目仍在
        // ============================================================================================

        [Fact]
        public void PhaseCard_RemovedFromCardFlow_ReadonlySummaryAndEditorGone()
        {
            // 批 C P1：剔除注释后判定 —— 我新增的注释里会出现「为何删」的键名/字段名，不算源码面
            string panel = SourceLockKit.StripComments(Src("src", "SkillForgePanel.cs"));
            // 卡片落点（只读摘要）与方法体整体删除：相位卡不再出现在卡片流里 ⇒ 无任何入口
            Assert.Equal(0, CountOf(panel, "BuildPhaseHooksSummary"));
            Assert.Equal(0, CountOf(panel, "BuildPhaseHooksEditor(s_paramScroll.content, def);"));
            // 路由分派也撤了（PhaseHooks 组永不会被选中）
            Assert.DoesNotContain("SkillForgeParamGroup.PhaseHooks:", panel);
            // 批 C P1（2026-12-11）：死代码编辑器及其已失效的探针载体同批删（字段无赋值点 ⇒ CS0649 编译不通）
            Assert.Equal(0, CountOf(panel, "private static void BuildPhaseHooksEditor(RectTransform content, SkillDefV3 def)"));
            Assert.Equal(0, CountOf(panel, "s_phaseAddBtn"));
            Assert.Equal(0, CountOf(panel, "forge.phase.add"));
            // 行构建/族载体仍按路径 A 保留（删它们要先动 dd_uiprobe 族）
            Assert.Contains("private static void BuildPhaseHookRow(RectTransform content, SkillDefV3 def, int index)", panel);
            Assert.Contains("s_phaseBtns.Add(phaseBtn);", panel);
            Assert.Contains("case \"phase\": return !ProbeGroupOpen(SkillForgeEditing.SkillForgeParamGroup.PhaseHooks);", panel);
            // 只读摘要唯一用到的定义库文件指路不得回来（剔注释后只查源码面）
            Assert.DoesNotContain("相位挂载已改为只读展示", SourceLockKit.StripComments(panel));
        }

        [Fact]
        public void ProbeCatalog_PhaseAddEntryRemoved_FamiliesKept()
        {
            string catalog = Src("src", "Core", "UiProbeCatalog.cs");
            // 端内陷阱：ProbeGroupOpen(PhaseHooks) 只看「卡被选中」，卡改路由后编辑器不建
            // ⇒ FeatureGated 的 forge.phase.add 会被判「应在场」而实际缺件（xUnit 抓不到，dd_uiprobe 才报）
            Assert.DoesNotContain("AddFixed(list, \"forge.phase.add\"", catalog);
            // 族条目仍在（族的缺席属合法，不受影响）
            Assert.Contains("\"forge.phase{i}\"", catalog);
            Assert.Contains("\"forge.phase{i}.del\"", catalog);
        }

        // ============================================================================================
        // 五、左栏卡片图标位已整体拆除（2026-12-08 清账）
        //    def.Icon 全库 1082 条（含 showcase 33 条）全空 + 运行时零渲染路径
        //    ⇒ 40×40 图标占位框永远空着，只暗示「将来会有图标」。锁形：控件/字段/辅助函数均不存在。
        // ============================================================================================

        [Fact]
        public void IconSlot_RemovedFromLeftCardRows()
        {
            // 剔注释后判定：历史记述可以留在注释里，但源码面（真建控件的地方）不得再有图标位痕迹
            string panel = SourceLockKit.StripComments(Src("src", "SkillForgePanel.cs"));
            Assert.DoesNotContain("IconFrame", panel);
            Assert.DoesNotContain("IconLabel", panel);
            Assert.DoesNotContain("ShortIconLabel", panel);
            Assert.DoesNotContain("CategoryColor", panel);
            // 预览 DTO 的 Icon 字段与赋值一并退役（数据层 def.Icon 不动，见上面的 DataLayer 锁）
            string catalog = SourceLockKit.StripComments(Src("src", "Core", "SkillForgeCatalog.cs"));
            Assert.DoesNotContain("card.Icon", catalog);
            Assert.DoesNotContain("public string Icon", catalog);
            // 卡片流仍正常产出名字与预览（拆图标没把卡片拆坏）
            Assert.Contains("row.Preview.text = card.Preview;", panel);
        }

        // ============================================================================================
        // 基础设施
        // ============================================================================================

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Src(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }
            return count;
        }
    }
}
