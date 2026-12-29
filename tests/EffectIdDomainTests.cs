using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 清债单「死分支清理」的回归防护。
    ///
    /// 背景：`PassiveRuntime.BuildSkillTags` 原本按 `ResolvedSkill.EffectId` 猜范围/控制/护盾/治疗/弹道/位移标签
    /// （aoe/nova/burst、control、shield、heal/cleanse、line/projectile、dash/mobility 六个分支）。
    /// 那批词在现行四表体系里根本不存在——`EffectId` 只是旧链路的展示标签，取值域被
    /// <see cref="SkillCatalog.CreateFromV2Rows"/>（主动 damage/support、被动 passive）、
    /// <see cref="SkillCatalog.CreateCustomDefData"/>（damage/support）与
    /// <see cref="SkillCatalog.FallbackEffectId"/>（damage）钉死，于是六个分支永不命中，已删除。
    ///
    /// 两条锁各管一头：
    /// 1. <see cref="ResolvedSkillEffectId_DomainIsExactlyDamageSupportPassive"/> 是**行为锁**——
    ///    真跑目录适配 + 解析，确认取值域只有 damage/support/passive，故删除分支零行为变化；
    /// 2. <see cref="BuildSkillTags_HasNoDeadEffectIdBranches"/> 是**源码回潮锁**（文本级，不验证行为，只防旧词分支长回来）
    ///    ——它挡不住语义破坏，只保证「若有人重新引入 effect_id 猜词，这里先红」。
    ///    匹配前先剔掉 `//` 注释：本文件的删除说明注释里就写着那批旧词，不剔会假红。
    /// </summary>
    public sealed class EffectIdDomainTests
    {
        // ---------------- 1. 行为锁：EffectId 取值域 ----------------

        [Fact]
        public void ResolvedSkillEffectId_DomainIsExactlyDamageSupportPassive()
        {
            var activeWithDamage = new ActiveSkillRowV2
            {
                SkillId = "W91_A01",
                WuhunId = "W91",
                Slot = 1,
                School = "强攻",
                NameBase = "试斩",
                Payloads = new List<SkillPayloadSpec> { Payload(SkillPayloadKind.Damage, "damage:scale=1,type=slash") }
            };
            var activeSupport = new ActiveSkillRowV2
            {
                SkillId = "W91_A02",
                WuhunId = "W91",
                Slot = 2,
                School = "控制",
                NameBase = "试缚",
                Payloads = new List<SkillPayloadSpec>()
            };
            var passive = new PassiveSkillRowV2
            {
                SkillId = "W91_P01",
                WuhunId = "W91",
                Slot = 1,
                NameBase = "试息",
                Mode = PassiveMode.Permanent
            };

            var catalog = SkillCatalog.CreateFromV2Rows(
                new[] { activeWithDamage, activeSupport }, new[] { passive });

            var damageId = catalog.Resolve(new SkillRefRecord
            {
                WuhunId = "W91", SkillId = "W91_A01", Type = "active", Slot = 1, Order = 1
            }).EffectId;
            var supportId = catalog.Resolve(new SkillRefRecord
            {
                WuhunId = "W91", SkillId = "W91_A02", Type = "active", Slot = 2, Order = 2
            }).EffectId;
            var passiveId = catalog.Resolve(new SkillRefRecord
            {
                WuhunId = "W91", SkillId = "W91_P01", Type = "passive", Slot = 1, Order = 3
            }).EffectId;
            // 未命中任何行 → Fallback 条目，EffectId 落回 FallbackEffectId
            var fallbackId = catalog.Resolve(new SkillRefRecord
            {
                WuhunId = "W91", SkillId = "W91_A99", Type = "active", Slot = 9, Order = 9
            }).EffectId;

            Assert.Equal("damage", damageId);
            Assert.Equal("support", supportId);
            Assert.Equal("passive", passiveId);
            Assert.Equal(SkillCatalog.FallbackEffectId, fallbackId);

            // 取值域收口：任何解析结果的 EffectId 都只能是这三个词，旧猜词（aoe/nova/burst/…）不可能出现。
            var domain = new HashSet<string>(StringComparer.Ordinal) { "damage", "support", "passive" };
            Assert.Contains(damageId, domain);
            Assert.Contains(supportId, domain);
            Assert.Contains(passiveId, domain);
            Assert.Contains(fallbackId, domain);
        }

        // ---------------- 2. 源码回潮锁：BuildSkillTags 不再按 effect_id 猜词 ----------------

        [Fact]
        public void BuildSkillTags_HasNoDeadEffectIdBranches()
        {
            string source = ReadSource("src", "PassiveRuntime.cs");
            string body = SliceBuildSkillTags(source);

            // 定位校验：锚点必须真抓到函数体，否则「找不到 = 全绿」是假锁。
            Assert.Contains("MapSchoolToScope(resolved.School)", body);
            Assert.Contains("ArchetypeRules.Classify", body);
            Assert.Contains("AddNormalizedTag(tags, extraTags[i])", body);

            string code = StripLineComments(body);

            // 命中式写法（`string eid = ...; eid == "x"`）整体禁回潮
            Assert.DoesNotContain("eid ==", code);

            // 旧 effect_id 词一个都不许留：它们只可能是死分支的残留
            string[] legacyWords =
            {
                "aoe", "nova", "burst", "control", "shield",
                "heal", "cleanse", "line", "projectile", "dash", "mobility"
            };
            for (int i = 0; i < legacyWords.Length; i++)
            {
                Assert.DoesNotContain("\"" + legacyWords[i] + "\"", code);
            }
        }

        // ---------------- 3. 同源锁：SkillCatalog 的 EffectId 赋值形态 ----------------

        [Fact]
        public void SkillCatalog_EffectIdAssignmentsStayInTheThreeWordDomain()
        {
            string source = ReadSource("src", "Core", "SkillCatalog.cs");
            string[] lines = source.Split('\n');
            int seen = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.IndexOf("EffectId =", StringComparison.Ordinal) < 0) continue;
                seen++;

                bool allowed = line.IndexOf("FallbackEffectId", StringComparison.Ordinal) >= 0
                    || line.IndexOf("matched.EffectId", StringComparison.Ordinal) >= 0
                    || line.IndexOf("\"damage\"", StringComparison.Ordinal) >= 0
                    || line.IndexOf("\"support\"", StringComparison.Ordinal) >= 0
                    || line.IndexOf("\"passive\"", StringComparison.Ordinal) >= 0;
                Assert.True(allowed, "SkillCatalog 里出现了三词域之外的 EffectId 赋值：" + line.Trim());
            }

            // 计数锁：赋值点若被大改（例如整段换写法）这条锁必须红，不许「一条没匹配 = 全绿」。
            // 8 = 两个字段默认值 + FallbackEffectId 常量 + 四处赋值（自定义定义 / 命中行 / fallback 行 / 主动行 / 被动行五处的合并口径，见现行源）。
            Assert.Equal(8, seen);
        }

        // ---------------- 工具 ----------------

        /// <summary>BuildSkillTags 函数体：起于签名，止于下一个成员声明（尾部锚点，避免花括号配平被字符串打断）。</summary>
        private static string SliceBuildSkillTags(string source)
        {
            const string head = "public static List<string> BuildSkillTags(";
            int start = source.IndexOf(head, StringComparison.Ordinal);
            Assert.True(start >= 0, "PassiveRuntime.cs 里找不到 BuildSkillTags 签名（改名了就要同步这条锁）");
            const string tail = "private static string MapSchoolToScope(";
            int end = source.IndexOf(tail, start + head.Length, StringComparison.Ordinal);
            Assert.True(end > start, "BuildSkillTags 之后找不到 MapSchoolToScope 尾部锚点");
            return source.Substring(start, end - start);
        }

        /// <summary>剔掉 `//` 行尾注释：删除说明注释里写着那批旧词，不剔会假红（该切片内无含 `//` 的字符串字面量）。</summary>
        private static string StripLineComments(string text)
        {
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                int at = lines[i].IndexOf("//", StringComparison.Ordinal);
                if (at >= 0) lines[i] = lines[i].Substring(0, at);
            }
            return string.Join("\n", lines);
        }

        private static SkillPayloadSpec Payload(SkillPayloadKind kind, string raw)
        {
            return new SkillPayloadSpec(kind, SkillParamMap.Empty, raw);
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
