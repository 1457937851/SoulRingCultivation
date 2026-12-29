using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 模块组装化批 B6：下拉收口 + 文案 + schema 跟随 + lint 同步（spec-modular-combat-2026-12-11 R2 §8）
    //
    // B5b 已把战斗 4 值（orbit_weapon_volley / ally_damage_share / special_traversal / death_ward_seal）
    // 从 SkillSpecialHandler 枚举 + wire 词表硬退役（Names 10→6 / enum 11→7）。B6 收的是**面板/UI 一致性**：
    //
    //   ① 下拉收口：skillforge「特殊机制」卡下拉 = 6 个真实钩子 + none（none 与空串同解析为 None ⇒ 可选「无」清空）；
    //   ② 文案收口：SkillForgePanel「特殊机制」提示行 + 模块模板预览 + 术语表 ⇒ 生活/世界类口径，
    //      名单一律从 SkillV2Enums.SpecialHandlerNames 派生（禁手抄 wire 名 ⇒ B5b 之后还在写「环绕齐射 /
    //      位移跨越 / 死亡封印」，玩家会去找已经写不进来的钩子）；
    //   ③ 标签收口：SkillForgeFieldLabels.SpecialHandler 摘战斗 4 值中文名，存量旧数据走 default 原样回退（软回落）；
    //   ④ schema 跟随：SkillSchemaExporter 的 x-enum-whitelists / x-enum-notes 从枚举现取（本类把「跟随」钉死）；
    //   ⑤ 展示模板示范钩子决策：33 条展示模板继续不挂钩子（B5a/B5b 已摘），钩子示范只留模块模板一条
    //      （默认 spawn_obstacle，6 值之一）——保证「6 值有的选」但不给战斗钩子留示范。
    //
    // 本类只读 Core 公共面 / 源码文本，不碰进程级静态账本 ⇒ 不挂 [Collection]。
    // ============================================================================================
    public sealed class ModularB6HandlerUiCloseoutTests
    {
        /// <summary>
        /// 退役战斗值的中文旧标签（文案里**不得**再出现）：`ally_damage_share` 不列 —— 它的「分摊伤害」
        /// 仍是**载荷 kind** 的合法标签（另一概念），只有作为 special_handler 的那条标签被摘。
        /// </summary>
        private static readonly string[] s_retiredChineseLabels =
        {
            "环绕齐射", "位移跨越", "死亡封印"
        };

        /// <summary>B5b 硬退役的 4 个 special_handler wire 名（负控字面量；与 RetiredSpecialHandlerNames 互证）。</summary>
        private static readonly string[] s_retiredWires =
        {
            "orbit_weapon_volley", "ally_damage_share", "special_traversal", "death_ward_seal"
        };

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        // ---------------------------------------------------------------- ① 下拉收口

        [Fact]
        public void HandlerDropdown_IsSixHandlersPlusNone_NoCombatResidue()
        {
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet("special_handler", out meta));

            SkillForgeControl c = SkillForgeFieldControls.BuildControl(meta, "");
            Assert.Equal(SkillDefControlKind.Select, c.ControlKind);

            // 6 个真实钩子 + 「无」（= 7 项；数字从枚举派生，禁写死）
            Assert.Equal(SkillV2Enums.SpecialHandlerNames.Count + 1, c.Options.Count);
            // 「无」项的 wire 是空串（SkillSpecialHandler.None 的规范 wire），下拉上显示为「无」
            Assert.Equal("", c.Options[0]);
            Assert.Equal("无", SkillForgeFieldLabels.SpecialHandler(c.Options[0]));
            Assert.Equal(SkillV2Enums.SpecialHandlerNames, c.Options.Skip(1).ToArray());

            // 负控一：4 个退役值一个都不在可选项里（B5b 前它们就在这张下拉里）
            for (int i = 0; i < s_retiredWires.Length; i++)
            {
                Assert.DoesNotContain(s_retiredWires[i], c.Options);
            }

            // 负控二（防锁假绿）：这 4 个字面量必须仍属于「退役值」——但 R4b 把**容忍墓碑**摘空了，
            // 所以正确口径变成：① 枚举解析仍然失败（不能被人重新登记成合法钩子）、② 仍在拒收台账里
            // （SkillLegacyRejectRules.RetiredHandlerValues）、③ 容忍表必须为空（不许再容忍）。
            for (int i = 0; i < s_retiredWires.Length; i++)
            {
                SkillSpecialHandler ignored;
                Assert.False(SkillV2Enums.TryParseSpecialHandler(s_retiredWires[i], out ignored), s_retiredWires[i]);
                Assert.Contains(s_retiredWires[i], SkillLegacyRejectRules.RetiredHandlerValues);
                Assert.DoesNotContain(s_retiredWires[i], SkillV2Enums.RetiredSpecialHandlerNames);
            }
            Assert.Empty(SkillV2Enums.RetiredSpecialHandlerNames);
        }

        [Fact]
        public void HandlerDropdown_NoneOption_ActuallyClearsHandler()
        {
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet("special_handler", out meta));
            string noneWire = SkillForgeFieldControls.BuildControl(meta, "").Options[0];

            // 下拉里的「无」必须真能落盘：不管是空串项本身、还是手敲 wire `none`，都归一为 None（同一哨兵）
            var def = new SkillDefV3 { SpecialHandler = SkillSpecialHandler.ConjureFood };
            Assert.True(SkillForgeFieldAccess.SetValue(def, "special_handler", noneWire));
            Assert.Equal(SkillSpecialHandler.None, def.SpecialHandler);
            Assert.Equal("", SkillForgeFieldAccess.GetValue(def, "special_handler"));

            def.SpecialHandler = SkillSpecialHandler.ConjureFood;
            Assert.True(SkillForgeFieldAccess.SetValue(def, "special_handler", "none"));
            Assert.Equal(SkillSpecialHandler.None, def.SpecialHandler);

            // 反证：六个真实钩子各自也都能写回（下拉其余 6 项不是摆设）
            for (int i = 0; i < SkillV2Enums.SpecialHandlerNames.Count; i++)
            {
                string wire = SkillV2Enums.SpecialHandlerNames[i];
                Assert.True(SkillForgeFieldAccess.SetValue(def, "special_handler", wire), wire);
                Assert.Equal(wire, SkillForgeFieldAccess.GetValue(def, "special_handler"));
            }
        }

        // ---------------------------------------------------------------- ② 文案收口

        [Fact]
        public void HandlerChoices_SingleSource_LifeOnly()
        {
            string choices = SkillForgeFieldLabels.SpecialHandlerChoices();

            // 名单逐项 = 枚举顺序 + 标签表（单源；增删钩子只改枚举一处）
            var expected = new List<string>(SkillV2Enums.SpecialHandlerNames.Count);
            for (int i = 0; i < SkillV2Enums.SpecialHandlerNames.Count; i++)
            {
                expected.Add(SkillForgeFieldLabels.SpecialHandler(SkillV2Enums.SpecialHandlerNames[i]));
            }
            Assert.Equal(string.Join(" / ", expected), choices);

            Assert.Contains("世界钩子", choices);
            Assert.Contains("制作工坊", choices);
            for (int i = 0; i < s_retiredChineseLabels.Length; i++)
            {
                Assert.DoesNotContain(s_retiredChineseLabels[i], choices);
            }
        }

        [Fact]
        public void PanelHandlerHint_NoCombatWording_AndDerivedFromEnum()
        {
            string panel = ReadSource("src/SkillForgePanel.cs");

            // ① 提示行必须走单源 helper（禁再抄一份名单）
            Assert.Contains("SkillForgeFieldLabels.SpecialHandlerChoices()", panel, StringComparison.Ordinal);

            // ② 整个面板源码不得再出现战斗 4 值的旧中文名（B5b 之前提示行写着「环绕齐射 / 位移跨越 / 死亡封印等」）
            for (int i = 0; i < s_retiredChineseLabels.Length; i++)
            {
                Assert.DoesNotContain(s_retiredChineseLabels[i], panel);
            }
            for (int i = 0; i < s_retiredWires.Length; i++)
            {
                Assert.DoesNotContain(s_retiredWires[i], panel);
            }

            // ③ 提示行本身点了「无 = 不启用」这条出口（作者要能看懂怎么清空钩子）
            int hintAt = panel.IndexOf("HandlerHintRow", StringComparison.Ordinal);
            Assert.True(hintAt >= 0, "找不到 HandlerHintRow 提示行");
            int lineEnd = panel.IndexOf('\n', hintAt);
            string hintLine = lineEnd > hintAt ? panel.Substring(hintAt, lineEnd - hintAt) : panel.Substring(hintAt);
            Assert.Contains("不启用", hintLine, StringComparison.Ordinal);
        }

        [Fact]
        public void ModuleTemplatePreview_FollowsSixValues()
        {
            List<SkillTemplate> modules = SkillDefV3TemplateSeeds.BuildModuleTemplates();
            SkillTemplate handlerModule = modules.First(t => string.Equals(t.Id, SkillForgeModular.ModuleHandlerId, StringComparison.Ordinal));

            // 预览名单 = 单源句（禁手抄；B5b 前这里是「生成障碍/生命食物/世界钩子」）。
            // 「生命食物」既不是真标签也不是合法 wire，属手抄漂移的活标本。
            Assert.Contains(SkillForgeFieldLabels.SpecialHandlerChoices(), handlerModule.Meta.Preview, StringComparison.Ordinal);
            Assert.DoesNotContain("生命食物", handlerModule.Meta.Preview);
            for (int i = 0; i < s_retiredChineseLabels.Length; i++)
            {
                Assert.DoesNotContain(s_retiredChineseLabels[i], handlerModule.Meta.Preview);
            }

            // 示范钩子 = 6 值之一（默认生成障碍），不是退役值、也不是 None（要有示范）
            Assert.Equal(SkillSpecialHandler.SpawnObstacle, handlerModule.Definition.SpecialHandler);
            Assert.Contains(SkillV2Enums.ToWire(handlerModule.Definition.SpecialHandler), SkillV2Enums.SpecialHandlerNames);
        }

        // ---------------------------------------------------------------- ③ 标签软回落

        [Fact]
        public void FieldLabels_RetiredHandlerWires_SoftFallbackToWire()
        {
            Assert.Equal("无", SkillForgeFieldLabels.SpecialHandler(""));
            Assert.Equal("无", SkillForgeFieldLabels.SpecialHandler("none"));

            // 4 个退役值：不再给中文名，原样回退 wire（软回落 —— 存量旧库/外部手写 JSON 显示不崩、不吞信息）
            for (int i = 0; i < s_retiredWires.Length; i++)
            {
                Assert.Equal(s_retiredWires[i], SkillForgeFieldLabels.SpecialHandler(s_retiredWires[i]));
            }

            // 6 个真实钩子：逐项必须有中文名（≠ wire 本身），防「一把删光全部标签」的假绿
            for (int i = 0; i < SkillV2Enums.SpecialHandlerNames.Count; i++)
            {
                string wire = SkillV2Enums.SpecialHandlerNames[i];
                string label = SkillForgeFieldLabels.SpecialHandler(wire);
                Assert.NotEqual(wire, label);
                Assert.False(string.IsNullOrEmpty(label), wire);
            }
        }

        // ---------------------------------------------------------------- ④ schema 跟随

        [Fact]
        public void SchemaWhitelist_FollowsEnumSixValues()
        {
            using (JsonDocument doc = JsonDocument.Parse(SkillSchemaExporter.BuildSchemaJson()))
            {
                var whitelists = doc.RootElement.GetProperty("x-enum-whitelists");
                var arr = whitelists.GetProperty("special_handler").EnumerateArray().Select(e => e.GetString()).ToArray();
                Assert.Equal(SkillV2Enums.SpecialHandlerNames, arr);

                for (int i = 0; i < s_retiredWires.Length; i++)
                {
                    Assert.DoesNotContain(s_retiredWires[i], arr);
                }

                string note = doc.RootElement.GetProperty("x-enum-notes").GetProperty("special_handler").GetString();
                Assert.Contains(
                    SkillV2Enums.SpecialHandlerNames.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 个真实钩子",
                    note, StringComparison.Ordinal);
            }

            // 人类可读版（vocabulary.md）同源：枚举节标题项数 = Names 计数
            string vocabulary = SkillSchemaExporter.BuildVocabularyMd();
            Assert.Contains("### special_handler（" + SkillV2Enums.SpecialHandlerNames.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 项）", vocabulary, StringComparison.Ordinal);
        }

        // ---------------------------------------------------------------- ⑤ 展示模板示范钩子决策

        [Fact]
        public void ShowcaseTemplates_CarryNoHandlerDemo()
        {
            // 决策（B6 定稿）：33 条展示模板继续**不挂钩子**——钩子示范只在模块模板里留一条（6 值之一）。
            // 这样「6 值有的选」有真范例，而战斗 4 值不会借展示模板复活成示范写法。
            List<SkillTemplate> showcase = SkillDefV3TemplateSeeds.BuildShowcaseTemplates();
            Assert.True(showcase.Count > 0, "展示模板清单为空");
            for (int i = 0; i < showcase.Count; i++)
            {
                SkillTemplate t = showcase[i];
                Assert.NotNull(t.Definition);
                Assert.Equal(SkillSpecialHandler.None, t.Definition.SpecialHandler);
            }

            // 反证：模块模板那一条示范仍在（否则「不挂钩子」会退化成「全仓没有钩子示范」）
            List<SkillTemplate> modules = SkillDefV3TemplateSeeds.BuildModuleTemplates();
            Assert.Contains(modules, t => t.Definition.SpecialHandler != SkillSpecialHandler.None);
        }
    }
}
