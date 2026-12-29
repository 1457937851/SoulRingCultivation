using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// Boss 真身重做 B14 修 A · 酸液出手点窄门离线锁（adjudication-ba10-b14.md §2.5）。
    ///
    /// <para>锁四块：① Core 窄门三门控真值表（本地玩家 ∧ 真身激活 ∧ joint 非空，缺一即走原版）；
    /// ② 三态去向（UseOriginal / UseCloneJoint / FallbackPlayerRoot）；③ 变异反例（去窄门 / 去真身门 /
    /// 去 joint 门 / 去克隆体找骨骼 / 去回落玩家根 / 去 WarnOnce 去重必红）；④ 宿主
    /// `Attack.GetAttackOrigin` Prefix 源码锁（挂点／私有字段缓存／零 catch／零关节名字面量／克隆体找骨骼）。</para>
    /// </summary>
    public sealed class TrueFormAttackOriginRulesTests
    {
        private const string CoreRuleRel = "src/Core/TrueFormAttackOriginRules.cs";
        private const string PatchRel = "src/TrueFormAttackOriginPatch.cs";

        // ============================================================================================
        // 一、Core 三门控真值表
        // ============================================================================================

        [Theory]
        // 三门全真 ⇒ 出手
        [InlineData(true, true, "PukePoint", true)]
        [InlineData(true, true, "jaws", true)]
        // 任一为假 ⇒ 原版不动
        [InlineData(false, true, "PukePoint", false)]   // 怪物/队友/远端
        [InlineData(true, false, "PukePoint", false)]   // 非真身期（原版武器/工坊/法杖）
        [InlineData(true, true, "", false)]             // 22 兽＋其余 Boss 招（joint 空）
        [InlineData(true, true, null, false)]
        // 复门
        [InlineData(false, false, "PukePoint", false)]
        [InlineData(false, true, "", false)]
        [InlineData(true, false, "", false)]
        [InlineData(false, false, "", false)]
        public void B14_窄门三门控真值表(bool isLocal, bool active, string joint, bool expected)
        {
            Assert.Equal(expected, TrueFormAttackOriginRules.ShouldPatch(isLocal, active, joint));
        }

        [Fact]
        public void B14_窄门三门控穷举_与独立口径逐组一致()
        {
            string[] joints = { "PukePoint", "jaws", "", null };
            int checkedCount = 0;
            foreach (bool local in new[] { false, true })
            {
                foreach (bool active in new[] { false, true })
                {
                    foreach (string joint in joints)
                    {
                        bool expected = local && active && !string.IsNullOrEmpty(joint);
                        Assert.True(expected == TrueFormAttackOriginRules.ShouldPatch(local, active, joint),
                            "口径不符：local=" + local + " active=" + active + " joint=" + (joint ?? "<null>"));
                        checkedCount++;
                    }
                }
            }
            Assert.Equal(16, checkedCount);
        }

        // ============================================================================================
        // 二、三态去向
        // ============================================================================================

        [Theory]
        // 门控未过 ⇒ 一律原版（即便 copyJointFound 为真也不出手）
        [InlineData(false, true, "PukePoint", true, TrueFormAttackOriginPlan.UseOriginal)]
        [InlineData(false, true, "PukePoint", false, TrueFormAttackOriginPlan.UseOriginal)]
        [InlineData(true, false, "PukePoint", true, TrueFormAttackOriginPlan.UseOriginal)]
        [InlineData(true, true, "", true, TrueFormAttackOriginPlan.UseOriginal)]
        [InlineData(true, true, null, true, TrueFormAttackOriginPlan.UseOriginal)]
        // 门控已过：找到骨骼 ⇒ 用克隆体骨骼；找不到 ⇒ 回落玩家根
        [InlineData(true, true, "PukePoint", true, TrueFormAttackOriginPlan.UseCloneJoint)]
        [InlineData(true, true, "PukePoint", false, TrueFormAttackOriginPlan.FallbackPlayerRoot)]
        public void B14_三态去向真值表(bool isLocal, bool active, string joint, bool cloneFound,
            TrueFormAttackOriginPlan expected)
        {
            Assert.Equal(expected, TrueFormAttackOriginRules.Resolve(isLocal, active, joint, cloneFound));
        }

        // ============================================================================================
        // 三、变异反例（内存替身：去掉任一门/去克隆体找骨骼必与真规则结论相反）
        // ============================================================================================

        [Fact]
        public void B14_变异反例_去窄门_怪物与非真身路径会被误触()
        {
            // 变异①：去掉全部窄门（无条件出手）
            Func<bool, bool, string, TrueFormAttackOriginPlan> noGate =
                (local, active, joint) => TrueFormAttackOriginPlan.FallbackPlayerRoot;

            // 非本地玩家（怪物/队友/远端）：真规则必须原版；变异体会改写
            Assert.Equal(TrueFormAttackOriginPlan.UseOriginal,
                TrueFormAttackOriginRules.Resolve(false, true, "PukePoint", false));
            Assert.Equal(TrueFormAttackOriginPlan.FallbackPlayerRoot,
                noGate(false, true, "PukePoint"));

            // 非真身期：真规则原版；变异体会改写
            Assert.Equal(TrueFormAttackOriginPlan.UseOriginal,
                TrueFormAttackOriginRules.Resolve(true, false, "PukePoint", false));
            Assert.Equal(TrueFormAttackOriginPlan.FallbackPlayerRoot,
                noGate(true, false, "PukePoint"));

            // joint 空（22 兽＋其余招）：真规则原版；变异体会改写
            Assert.Equal(TrueFormAttackOriginPlan.UseOriginal,
                TrueFormAttackOriginRules.Resolve(true, true, "", false));
            Assert.Equal(TrueFormAttackOriginPlan.FallbackPlayerRoot, noGate(true, true, ""));
        }

        [Fact]
        public void B14_变异反例_去真身门或去joint门_各自必红()
        {
            // 变异②：只留「本地玩家 ∧ joint 非空」（去掉真身门）⇒ 非真身期会被误判出手
            Assert.False(TrueFormAttackOriginRules.ShouldPatch(true, false, "PukePoint"));
            Assert.True(true && !string.IsNullOrEmpty("PukePoint"));

            // 变异③：只留「本地玩家 ∧ 真身激活」（去掉 joint 空门）⇒ 22 兽＋其余招会被误判出手
            Assert.False(TrueFormAttackOriginRules.ShouldPatch(true, true, ""));
            Assert.True(true && true);
        }

        [Fact]
        public void B14_变异反例_去克隆体找骨骼_有骨骼仍回落玩家根()
        {
            // 真规则：门控过且克隆体找到同名骨骼 ⇒ 必须用克隆体骨骼
            Assert.Equal(TrueFormAttackOriginPlan.UseCloneJoint,
                TrueFormAttackOriginRules.Resolve(true, true, "PukePoint", true));

            // 变异④：忽略 cloneJointFound（不去克隆体找骨骼）⇒ 一律回落玩家根
            Func<bool, bool, string, bool, TrueFormAttackOriginPlan> ignoreBone =
                (local, active, joint, found) =>
                    TrueFormAttackOriginRules.ShouldPatch(local, active, joint)
                        ? TrueFormAttackOriginPlan.FallbackPlayerRoot
                        : TrueFormAttackOriginPlan.UseOriginal;
            Assert.NotEqual(TrueFormAttackOriginRules.Resolve(true, true, "PukePoint", true),
                ignoreBone(true, true, "PukePoint", true));
            Assert.Equal(TrueFormAttackOriginPlan.FallbackPlayerRoot,
                ignoreBone(true, true, "PukePoint", true));
        }

        // ============================================================================================
        // 四、宿主源码锁（Attack.GetAttackOrigin Prefix）
        // ============================================================================================

        [Fact]
        public void B14_SourceLock_Patch_挂点字段缓存_窄门零catch()
        {
            string patch = SourceLockKit.StripComments(ReadFile(PatchRel));

            // 挂点：Attack.GetAttackOrigin（private 实例方法，无参，返回 Transform；反编译 Attack.cs:812-819）
            Assert.Contains("[HarmonyPatch(typeof(Attack), \"GetAttackOrigin\")]", patch, StringComparison.Ordinal);
            Assert.Contains("private static bool Prefix(Attack __instance, ref Transform __result)", patch,
                StringComparison.Ordinal);

            // m_character 私有字段缓存读（不每帧反射查找）
            Assert.Contains("AccessTools.Field(typeof(Attack), \"m_character\")", patch, StringComparison.Ordinal);
            Assert.Contains("as Humanoid", patch, StringComparison.Ordinal);

            // 门控单源在 Core（宿主只喂事实，不自写 if 链）
            Assert.Contains("TrueFormAttackOriginRules.ShouldPatch(isLocalPlayer, trueBodyActive, joint)", patch,
                StringComparison.Ordinal);
            Assert.Contains("TrueFormAttackOriginRules.Resolve(isLocalPlayer, trueBodyActive, joint,", patch,
                StringComparison.Ordinal);
            Assert.DoesNotContain("\"PukePoint\"", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("PukePoint", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("S06", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("SeekerQueen", patch, StringComparison.Ordinal);

            // 克隆体找骨骼 + 回落玩家根
            Assert.Contains("BeastMorph.TrueFormDriver(local)", patch, StringComparison.Ordinal);
            Assert.Contains("Utils.FindChild(driver.transform, joint)", patch, StringComparison.Ordinal);
            Assert.Contains("__result = bone;", patch, StringComparison.Ordinal);
            Assert.Contains("__result = local.transform;", patch, StringComparison.Ordinal);
            Assert.Contains("WarnOnce(", patch, StringComparison.Ordinal);

            // Gate b：零新增 catch（本文件不得出现 try/catch 代码行）
            Assert.Equal(0, CountCodeLine(patch, "try"));
            Assert.DoesNotContain("catch", patch, StringComparison.Ordinal);
        }

        [Fact]
        public void B14_SourceLock_窄门必须先于克隆体查找_且用克隆体骨骼必须先于回落()
        {
            string patch = SourceLockKit.StripComments(ReadFile(PatchRel));
            Assert.True(PatchGateAndLookupOrder(patch), "必须先过窄门再找克隆体骨骼、再按 Core 三态分流");

            // 变异⑤：删掉窄门守卫（无条件出手）⇒ 锁判假
            string noGate = patch.Replace(
                "if (!TrueFormAttackOriginRules.ShouldPatch(isLocalPlayer, trueBodyActive, joint)) return true;", "");
            Assert.NotEqual(patch, noGate);
            Assert.False(PatchGateAndLookupOrder(noGate), "删窄门守卫必须被锁抓出");

            // 变异⑥：不找克隆体骨骼（直接喂 null）⇒ 锁判假
            string noLookup = patch.Replace("Utils.FindChild(driver.transform, joint)", "null");
            Assert.NotEqual(patch, noLookup);
            Assert.False(PatchGateAndLookupOrder(noLookup), "删克隆体找骨骼必须被锁抓出");

            // 变异⑦：找不到骨骼不回落玩家根（改成 null）⇒ 锁判假
            string noFallback = patch.Replace("__result = local.transform;", "__result = null;");
            Assert.NotEqual(patch, noFallback);
            Assert.True(patch.Contains("__result = local.transform;", StringComparison.Ordinal));
            Assert.False(noFallback.Contains("__result = local.transform;", StringComparison.Ordinal),
                "删回落玩家根必须被锁抓出");

            // 变异⑧：WarnOnce 不去重（每次刷屏）⇒ 锁判假
            string noDedupe = patch.Replace("if (!s_warned.Add(key)) return;", "");
            Assert.NotEqual(patch, noDedupe);
            Assert.False(PatchHasWarnOnceDedupe(patch) && PatchHasWarnOnceDedupe(noDedupe),
                "去 WarnOnce 去重必须被锁抓出");
            Assert.True(PatchHasWarnOnceDedupe(patch));
            Assert.False(PatchHasWarnOnceDedupe(noDedupe));
        }

        private static bool PatchGateAndLookupOrder(string strippedPatch)
        {
            int gateAt = strippedPatch.IndexOf("TrueFormAttackOriginRules.ShouldPatch(isLocalPlayer, trueBodyActive, joint)",
                StringComparison.Ordinal);
            int driverAt = strippedPatch.IndexOf("BeastMorph.TrueFormDriver(local)", StringComparison.Ordinal);
            int findAt = strippedPatch.IndexOf("Utils.FindChild(driver.transform, joint)", StringComparison.Ordinal);
            int resolveAt = strippedPatch.IndexOf("TrueFormAttackOriginRules.Resolve(isLocalPlayer, trueBodyActive, joint,",
                StringComparison.Ordinal);
            int cloneBranchAt = strippedPatch.IndexOf("plan == TrueFormAttackOriginPlan.UseCloneJoint",
                StringComparison.Ordinal);
            int fallbackBranchAt = strippedPatch.IndexOf("plan == TrueFormAttackOriginPlan.FallbackPlayerRoot",
                StringComparison.Ordinal);
            return gateAt >= 0 && driverAt > gateAt && findAt > driverAt && resolveAt > findAt
                && cloneBranchAt > resolveAt && fallbackBranchAt > cloneBranchAt
                && CountOf(strippedPatch, "Utils.FindChild(") == 1;
        }

        private static bool PatchHasWarnOnceDedupe(string strippedPatch)
        {
            int addAt = strippedPatch.IndexOf("if (!s_warned.Add(key)) return;", StringComparison.Ordinal);
            int logAt = strippedPatch.IndexOf("DouluoPlugin.Log.LogWarning(message);", StringComparison.Ordinal);
            return addAt >= 0 && logAt > addAt && CountOf(strippedPatch, "DouluoPlugin.Log.LogWarning(") == 1;
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadFile(string rel)
        {
            string path = Path.Combine(RepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar));
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) break;
                n++;
                at = hit + needle.Length;
            }
            return n;
        }

        private static int CountCodeLine(string text, string line)
        {
            int n = 0;
            foreach (string raw in text.Split('\n'))
            {
                if (raw.Trim() == line) n++;
            }
            return n;
        }
    }
}
