using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // S9a（B08/B09，2026-12-17）· **施工面源码锁**
    //
    // 宿主工程带 Unity 依赖、离线跑不了行为 ⇒ 纯规则测试（SoulWeaponToolDamageTests）证不了
    // 「真的把 m_chop / m_pickaxe 写回 Unity 的 HitData.DamageTypes 了」，这里用真实文本子串钉四条接线：
    //   ① `VectorToDamageTypes` 必须把 ChopValue / PickaxeValue 写进 `d.m_chop` / `d.m_pickaxe`；
    //   ② `ApplySoulStats` 必须把源 prefab（`src.m_damages`）的 `m_chop` / `m_pickaxe` 传进 Core 构造点；
    //   ③ `m_toolTier` 的写入口径（S9a 负锁 → S9b 按尘 07:2x 拍板反转）：只有 W02/W15/W20 写入，

    //      来源单源 ToolTierProgressRules；其它武魂仍零写入、且绝不写回原版 prefab 共享数据；
    //   ④ 工具伤害路径**不得**新增任何 cap / 钳制 / 上限（数值异常要暴露，不许掩盖）。
    // 另加两条防漂移锁：`MainDamageType` 只看 8 口径（不看 m_chop/m_pickaxe）、`ToDamageTypes` 仍走 8 口径向量。
    // ============================================================================================
    public sealed class ToolDamageWiringLockTests
    {
        /// <summary>锁①：写回口确实把工具分量写进原版 DamageTypes（B08/B09 的核心接线）。</summary>
        [Fact]
        public void SourceLock01_VectorToDamageTypes_WritesChopAndPickaxeBack()
        {
            string text = ReadSource("src", "SkillSystem.cs");
            string body = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(
                text, "private static HitData.DamageTypes VectorToDamageTypes(SoulWeaponRules.DamageVector v)"));

            Assert.Contains("d.m_chop = v.ChopValue;", body, StringComparison.Ordinal);
            Assert.Contains("d.m_pickaxe = v.PickaxeValue;", body, StringComparison.Ordinal);
            // 既有 8 口径写回一个都不能少
            Assert.Contains("d.m_blunt = v.BluntValue;", body, StringComparison.Ordinal);
            Assert.Contains("d.m_slash = v.SlashValue;", body, StringComparison.Ordinal);
            Assert.Contains("d.m_pierce = v.PierceValue;", body, StringComparison.Ordinal);
            Assert.Contains("d.m_fire = v.FireValue;", body, StringComparison.Ordinal);
            Assert.Contains("d.m_frost = v.FrostValue;", body, StringComparison.Ordinal);
            Assert.Contains("d.m_poison = v.PoisonValue;", body, StringComparison.Ordinal);
            Assert.Contains("d.m_lightning = v.LightningValue;", body, StringComparison.Ordinal);
            Assert.Contains("d.m_spirit = v.SpiritValue;", body, StringComparison.Ordinal);
        }

        /// <summary>锁②：ApplySoulStats 必须把源 prefab 的 m_chop / m_pickaxe 传进 Core 构造点，并写回 sd.m_damages。</summary>
        [Fact]
        public void SourceLock02_ApplySoulStats_PassesSourceToolComponents_AndWritesBack()
        {
            string text = ReadSource("src", "SkillSystem.cs");
            string body = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(
                text, "public static void ApplySoulStats(ItemDrop.ItemData item, SoulState soul)"));

            Assert.Equal(1, CountOf(body, "BuildWeaponDamageVector("));
            // Q25/§6：source 8 分量 + 工具分量整体交给 Core（原版 8 口径按比例拆分，不再只传 MainDamageType 单类型）
            Assert.Contains("new SoulWeaponRules.DamageVector(src.m_damages.m_blunt, src.m_damages.m_slash, src.m_damages.m_pierce,", body, StringComparison.Ordinal);
            Assert.Contains("src.m_damages.m_fire, src.m_damages.m_frost, src.m_damages.m_poison, src.m_damages.m_lightning, src.m_damages.m_spirit,", body, StringComparison.Ordinal);
            Assert.Contains("src.m_damages.m_chop, src.m_damages.m_pickaxe);", body, StringComparison.Ordinal);
            Assert.Contains("SoulWeaponRules.BuildWeaponDamageVector(sourceVec, soul.SoulId, tierIndex, dmg);", body, StringComparison.Ordinal);
            Assert.Contains("sd.m_damages = VectorToDamageTypes(damageVec);", body, StringComparison.Ordinal);
            // 源取的是 BaseShared 出来的干净 prefab（src），不是已经被改过的 sd
            Assert.Contains("var src = BaseShared(item);", body, StringComparison.Ordinal);
            // 反向锁：不得在宿主另写一份 m_chop / m_pickaxe 的赋值（必须走 Core 单源 VectorToDamageTypes）
            Assert.DoesNotContain("sd.m_damages.m_chop =", body, StringComparison.Ordinal);
            Assert.DoesNotContain("sd.m_damages.m_pickaxe =", body, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁③（S9a 负锁 → S9b 按尘 07:2x 拍板「Boss 进度彻底取代觉醒随机档位」同步）：
        /// W02/W20（斧列）/ W15（镐列）写入 m_toolTier 且来源单源 ToolTierProgressRules；
        /// 其它武魂仍零写入（判定在 Core 的单源 TryGetToolTier 里，宿主只对返回 true 的武魂赋值）；
        /// 写在 CloneByFields 出来的 sd（克隆）上，绝不写回 BaseShared 干净 prefab（防共享污染）。
        /// </summary>
        [Fact]
        public void SourceLock03_ToolTierWrittenOnlyForToolSouls_FromSingleSource()
        {
            string skillSystem = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));
            string applyBody = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(
                ReadSource("src", "SkillSystem.cs"), "public static void ApplySoulStats(ItemDrop.ItemData item, SoulState soul)"));
            string helperBody = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(
                ReadSource("src", "SkillSystem.cs"), "private static void ApplyToolTierForProgress(ItemDrop.ItemData.SharedData sd, string soulId)"));

            // ApplySoulStats 调单源 helper（不是宿主编排自己的档位表）
            Assert.Equal(1, CountOf(applyBody, "ApplyToolTierForProgress(sd, soul.SoulId);"));
            // helper 必须走 Core 单源 TryGetToolTier；非工具武魂 return（不写）
            Assert.Contains("if (!ToolTierProgressRules.TryGetToolTier(soulId, DefeatedWorldBossCount(), out tier)) return;", helperBody, StringComparison.Ordinal);
            Assert.Contains("sd.m_toolTier = tier;", helperBody, StringComparison.Ordinal);
            // 唯一写点：整个 SkillSystem 里 m_toolTier 只出现在这一行赋值（防其它武魂悄悄写）
            Assert.Equal(1, CountOf(skillSystem, "m_toolTier"));
            // 不得写回原版 prefab 共享数据（src 是 BaseShared 干净引用）
            Assert.DoesNotContain("src.m_toolTier", skillSystem, StringComparison.Ordinal);
            // S9a 的克隆/赋值契约逐字保留（写的是 CloneByFields 副本）
            Assert.Contains("var sd = CloneByFields(src);", applyBody, StringComparison.Ordinal);
            Assert.Contains("item.m_shared = sd;", applyBody, StringComparison.Ordinal);
            int cloneAt = applyBody.IndexOf("var sd = CloneByFields(src);", StringComparison.Ordinal);
            int writeCallAt = applyBody.IndexOf("ApplyToolTierForProgress(sd, soul.SoulId);", StringComparison.Ordinal);
            Assert.True(cloneAt >= 0 && writeCallAt > cloneAt, "m_toolTier 必须在 CloneByFields 之后写到克隆 sd 上");
            // 负锁（保持）：不得在 ApplySoulStats 里另写一份 m_toolTier（宿主直接赋值绕开单源即红）
            Assert.DoesNotContain("sd.m_toolTier", applyBody, StringComparison.Ordinal);
        }

        /// <summary>锁④：工具伤害路径不得出现任何 cap / 钳制 / 上限（停手条件：数值异常要暴露，不许掩盖）。</summary>
        [Fact]
        public void SourceLock04_NoDamageCapOrClamp_InToolDamagePath()
        {
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "SoulWeaponRules.cs"));
            string buildBody = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(
                core, "public static DamageVector BuildWeaponDamageVector(DamageVector sourcePrefab, string soulId, int tierIndex, float totalAmount)"));
            string withBody = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(
                core, "private static DamageVector WithToolComponents(DamageVector v, float chop, float pickaxe)"));

            foreach (string body in new[] { buildBody, withBody })
            {
                Assert.DoesNotContain("Math.Clamp", body, StringComparison.Ordinal);
                Assert.DoesNotContain("Mathf.", body, StringComparison.Ordinal);
                Assert.DoesNotContain("Math.Min", body, StringComparison.Ordinal);
                Assert.DoesNotContain("Math.Max", body, StringComparison.Ordinal);
                Assert.DoesNotContain("cap", body, StringComparison.OrdinalIgnoreCase);
            }
            // 工具分量：仍为「源带 ⇒ 等于 totalAmount」（S9a 方案 B，不进 8 口径比例拆分）；8 口径本身已按原版比例拆分（§6）
            Assert.Contains("float chop = sourcePrefab.ChopValue > 0f ? totalAmount : 0f;", buildBody, StringComparison.Ordinal);
            Assert.Contains("float pickaxe = sourcePrefab.PickaxeValue > 0f ? totalAmount : 0f;", buildBody, StringComparison.Ordinal);

            string writeBack = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(
                ReadSource("src", "SkillSystem.cs"), "private static HitData.DamageTypes VectorToDamageTypes(SoulWeaponRules.DamageVector v)"));
            Assert.DoesNotContain("Math.Clamp", writeBack, StringComparison.Ordinal);
            Assert.DoesNotContain("Mathf.", writeBack, StringComparison.Ordinal);
        }

        /// <summary>锁⑤：Core 里 DamageVector 的工具通道存在、构造器仍兼容既有 8 参调用（默认 0），Total 仍是 8 口径合计。</summary>
        [Fact]
        public void SourceLock05_DamageVectorToolFields_AndEightArgCompatibility()
        {
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "SoulWeaponRules.cs"));
            Assert.Contains("public readonly float ChopValue;", core, StringComparison.Ordinal);
            Assert.Contains("public readonly float PickaxeValue;", core, StringComparison.Ordinal);
            // 构造器末尾两个参数必须有默认值 0 ⇒ 既有 8 参调用点逐字不变
            Assert.Contains("float chop = 0f, float pickaxe = 0f)", core, StringComparison.Ordinal);
            // Total 仍是 8 口径合计（不含工具分量）；ToolTotal 是独立字段
            string totalBlock = SourceLockKit.ExtractBracedBlockAfter(core, "public float Total", "Total 属性体");
            Assert.DoesNotContain("ChopValue", totalBlock, StringComparison.Ordinal);
            Assert.DoesNotContain("PickaxeValue", totalBlock, StringComparison.Ordinal);
            Assert.DoesNotContain("ToolTotal", totalBlock, StringComparison.Ordinal);
            Assert.Contains("public float ToolTotal", core, StringComparison.Ordinal);
        }

        /// <summary>锁⑥：MainDamageType 判据只看 8 口径（工具分量不是主伤类型，追加通道不得改判据）。</summary>
        [Fact]
        public void SourceLock06_MainDamageType_StillEightFieldsOnly()
        {
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "SoulWeaponRules.cs"));
            string mainBody = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(
                core, "public static string MainDamageType(DamageVector d)"));
            Assert.DoesNotContain("ChopValue", mainBody, StringComparison.Ordinal);
            Assert.DoesNotContain("PickaxeValue", mainBody, StringComparison.Ordinal);
            Assert.DoesNotContain("ToolTotal", mainBody, StringComparison.Ordinal);

            string skillSystem = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));
            string helper = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(
                skillSystem, "private static string MainDamageType(HitData.DamageTypes d)"));
            Assert.Contains("d.m_blunt", helper, StringComparison.Ordinal);
            Assert.Contains("d.m_slash", helper, StringComparison.Ordinal);
            Assert.Contains("d.m_pierce", helper, StringComparison.Ordinal);
            Assert.Contains("d.m_fire", helper, StringComparison.Ordinal);
            Assert.Contains("d.m_frost", helper, StringComparison.Ordinal);
            Assert.Contains("d.m_poison", helper, StringComparison.Ordinal);
            Assert.Contains("d.m_lightning", helper, StringComparison.Ordinal);
            Assert.Contains("d.m_spirit", helper, StringComparison.Ordinal);
            Assert.DoesNotContain("m_chop", helper, StringComparison.Ordinal);
            Assert.DoesNotContain("m_pickaxe", helper, StringComparison.Ordinal);
        }

        /// <summary>锁⑦：ToDamageTypes（徒手/真身普攻复用口）仍走 8 口径向量 ⇒ 工具分量为 0，行为逐位不变。</summary>
        [Fact]
        public void SourceLock07_ToDamageTypes_StillUsesEightFieldVector()
        {
            string skillSystem = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));
            string body = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(
                skillSystem, "internal static HitData.DamageTypes ToDamageTypes(string mainType, float amount)"));
            Assert.Contains("VectorToDamageTypes(SoulWeaponRules.ToVector(mainType, amount))", body, StringComparison.Ordinal);
            Assert.DoesNotContain("m_chop", body, StringComparison.Ordinal);
            Assert.DoesNotContain("m_pickaxe", body, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                n++;
                at += needle.Length;
            }
            return n;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
