using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 被动平衡重设计批 5（commit②）的**玩家说明落点**与**工坊改行越帽守卫**锁：
    /// ① 玩家说明单源常量（尘拍原文逐字），落点 = 工坊两行 notes + 工坊被动面板提示行（+ 平衡面板注记）；
    /// ② **不进自动描述**：<c>SkillForgeDescription.Generate</c> 的被动输出里不许出现这句话
    ///    （P1a/P1b 共 103 处精确串锁 + 描述讲效果不讲账单）；
    /// ③ 改已有行数值吃写侧帽 × f(n)（单源 <c>PassiveSlotKeys.TryGetDeclaredCap</c>），与解析层同判据。
    /// </summary>
    public sealed class PassivePlayerNoteBatchTests
    {
        private const string NoteText = "魂环年份放大：每条被动按教它那枚魂环的年份，最高 ×1.6（+15%/10 倍，封顶 +60%）；真身开启时真身被动 ×2。";

        // ============================================================================================
        // ① 单源常量 + 元数据落点
        // ============================================================================================

        [Fact]
        public void PlayerNote_IsLockedToTheDecidedWording()
        {
            // 尘拍原文逐字（改一个字都会让「玩家看到的」与「拍板的」分叉，所以这里锁字面值）
            Assert.Equal(NoteText, PassiveEffectRates.PlayerGrowthFreeNote);
        }

        [Fact]
        public void PlayerNote_LandsOnWorkshopPassiveRows()
        {
            ForgeFieldMeta stat = PassiveRow("effects.stat");
            ForgeFieldMeta value = PassiveRow("effects.value");
            Assert.Contains(PassiveEffectRates.PlayerGrowthFreeNote, stat.Notes);
            Assert.Contains(PassiveEffectRates.PlayerGrowthFreeNote, value.Notes);
        }

        [Fact]
        public void PlayerNote_LandsOnWorkshopPanelHintRow()
        {
            // 面板是宿主类（tests 只引用 Core）⇒ 用源码锁：提示行必须引单源常量，禁手抄一句
            string code = ReadSource("src", "SkillForgePanel.cs");
            int start = code.IndexOf("private static void BuildPassiveEffectRows(", StringComparison.Ordinal);
            Assert.True(start > 0, "SkillForgePanel 缺 BuildPassiveEffectRows（锚点漂移请同步本锁）");
            int end = code.IndexOf("private static void BuildPassiveStatRow(", start, StringComparison.Ordinal);
            Assert.True(end > start, "BuildPassiveEffectRows 之后缺 BuildPassiveStatRow（锚点漂移请同步本锁）");
            string body = code.Substring(start, end - start);
            Assert.Contains("PassiveEffectRates.PlayerGrowthFreeNote", body);
            Assert.Contains("BuildHintRow", body);
        }

        [Fact]
        public void PlayerNote_LandsOnBalancePanelRateHint()
        {
            // 批 6（D2）：第三落点 = 平衡面板被动费率区注记，必须落**尘拍原文**（不是只讲「按属性行计费」）
            Assert.Contains(PassiveEffectRates.PlayerGrowthFreeNote, SkillIntegralBalanceRules.PassiveRateSectionHint);
            Assert.Contains("最高 ×1.6", SkillIntegralBalanceRules.PassiveRateSectionHint);
            Assert.Contains("真身被动 ×2", SkillIntegralBalanceRules.PassiveRateSectionHint);
            // 同时保留原有两条口径（计费公式 + 只读/房主锁）
            Assert.Contains("PassiveEffectRates", SkillIntegralBalanceRules.PassiveRateSectionHint);
            Assert.Contains("治理-被动费率", SkillIntegralBalanceRules.PassiveRateSectionHint);
        }

        [Fact]
        public void PlayerNote_AllThreeDropPointsCarryTheSameText()
        {
            // 三落点同文本（单源常量的意义）：工坊两行 notes + 平衡面板注记；工坊面板提示行由源码锁覆盖
            Assert.Contains(PassiveEffectRates.PlayerGrowthFreeNote, PassiveRow("effects.stat").Notes);
            Assert.Contains(PassiveEffectRates.PlayerGrowthFreeNote, PassiveRow("effects.value").Notes);
            Assert.Contains(PassiveEffectRates.PlayerGrowthFreeNote, SkillIntegralBalanceRules.PassiveRateSectionHint);
        }

        // ============================================================================================
        // ② 不进 auto-desc
        // ============================================================================================

        [Fact]
        public void PlayerNote_NeverLeaksIntoAutoDescription()
        {
            SkillDefV3 def = PassiveDef();
            def.PassiveEffects["damage_pct"] = "10";
            def.PassiveEffects["stamina_cost_pct"] = "-6";
            string desc = SkillForgeDescription.Generate(def);
            Assert.False(string.IsNullOrEmpty(desc));
            Assert.DoesNotContain("魂环年份放大", desc);
            Assert.DoesNotContain("魂环年份", desc);
            Assert.DoesNotContain("最高 ×1.6", desc);
            Assert.DoesNotContain("真身被动 ×2", desc);

            // 源码锁：生成器本体不许引用这条常量（谁哪天「顺手加尾注」当场红）
            string gen = ReadSource("src", "Core", "SkillForgeDescription.cs");
            Assert.DoesNotContain("PlayerGrowthFreeNote", gen);
        }

        // ============================================================================================
        // ③ 改已有行越帽守卫（写侧帽 × f(n)）
        // ============================================================================================

        [Fact]
        public void Panel_EditExistingRow_UsesDeclaredCapTimesCountFactor()
        {
            string code = ReadSource("src", "SkillForgePanel.cs");
            int start = code.IndexOf("private static void BuildPassiveStatRow(", StringComparison.Ordinal);
            Assert.True(start > 0, "SkillForgePanel 缺 BuildPassiveStatRow（锚点漂移请同步本锁）");
            int end = code.IndexOf("private static void OnPassiveEffectRename(", start, StringComparison.Ordinal);
            Assert.True(end > start, "BuildPassiveStatRow 之后缺 OnPassiveEffectRename（锚点漂移请同步本锁）");
            string body = code.Substring(start, end - start);

            // 批 6（D3）：判据下沉 Core 单源（PassiveWriteCapRules.ValidateEdit 内部走 DeclaredCap = 基础帽 × f(n)）；
            // 面板只拿判据结果选人话文案 —— 语义由 PassiveWriteCapBatchTests 的**行为锁**钉死（token 锁不再当唯一证据）。
            Assert.Contains("PassiveWriteCapRules.ValidateEdit(def, captured, parsed, out writeCap)", body);
            Assert.Contains("PassiveWriteCapRules.Status.RowOverCap", body);
            Assert.Contains("SetRowError", body);
            // 越帽必须回填原值（不改定义），否则「拒了但已经写进去」比不拦更糟
            Assert.Contains("row.Input.text = value ?? \"\"", body);
        }

        [Fact]
        public void CapSemantics_CountFactorShrinksCapAsRowsGrow()
        {
            // 守卫依赖的算术（单源）：1 行 = 基础帽；3 行 = 基础帽 × 0.5（2026-12-25 F2：百分比类帽 100）
            float baseCap;
            Assert.True(PassiveSlotKeys.TryGetDeclaredCapBase("damage_pct", out baseCap));
            Assert.Equal(100f, baseCap, 3);
            float cap1, cap3;
            Assert.True(PassiveSlotKeys.TryGetDeclaredCap("damage_pct", 1, out cap1));
            Assert.True(PassiveSlotKeys.TryGetDeclaredCap("damage_pct", 3, out cap3));
            Assert.Equal(100f, cap1, 3);
            Assert.Equal(50f, cap3, 3);
            // 内置 3 键行 W15_P01a 的 stagger 6 ≪ 帽 50（百分比类）⇒ 帽不削内置
            float staggerCap3;
            Assert.True(PassiveSlotKeys.TryGetDeclaredCap("stagger_pct", 3, out staggerCap3));
            Assert.Equal(50f, staggerCap3, 3);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static ForgeFieldMeta PassiveRow(string field)
        {
            IReadOnlyList<ForgeFieldMeta> all = ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerPassive);
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Field, field, StringComparison.Ordinal)) return all[i];
            }
            Assert.Fail("passive 层缺字段：" + field);
            return null;
        }

        private static SkillDefV3 PassiveDef()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = "dd_custom_pnote",
                WuhunId = "W01",
                Name = "说明样本",
                Enabled = true,
                DefVersion = PassiveDefParamRules.ContainerDefVersion,
                PassiveMode = PassiveMode.Permanent,
                PassiveTrigger = PassiveTrigger.None,
                PassiveChance = 1f
            };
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
