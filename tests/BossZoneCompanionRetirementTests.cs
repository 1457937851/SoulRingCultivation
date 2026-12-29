using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // K-zone（尘拍板「毒域伴生废掉」，产品决策非崩溃修复）：
    //   「原版没有的自造领域」——S03 召软泥 / S06 召虫施放时由 BossMechanicRuntime 伴生触发的
    //   毒域(S03_zone)/酸域(S06_zone) 已废止：SpawnZoneCompanion 两处调用（真单位路径 / 幻影路径）与方法本体一并删除。
    //
    // 本锁面：
    //   ① 主正向锁：BossMechanicRuntime.cs（剔注释）里**零处** SpawnZoneCompanion；DispatchSummon 方法体内
    //      **零处** DispatchZone / BossMechanicKind.Zone（召唤不再伴生任何 Zone）。
    //   ② 变异反例（三处）：把 SpawnZoneCompanion 调用加回真单位路径 / 幻影路径，或在 DispatchSummon 里直调
    //      DispatchZone —— 同一谓词必须判红（防伴生回归）。
    //   ③ 保留不删锚（死代码留 A8 清尸波）：S03_zone/S06_zone 条目、case BossMechanicKind.Zone 分支、
    //      DispatchZone/DdBossZone/ZoneColor/ZoneDamageType 均仍在；机制计数 29 不变（S03=4 / S06=5）。
    //
    // 统一写法：判据抽纯谓词，正本 Assert.True + 变异本 Assert.False 并先自证变异真的发生；
    // 取文本一律先 SourceLockKit.StripComments（注释里同名串会满足 Contains = 假绿）。
    public sealed class BossZoneCompanionRetirementTests
    {
        private const string DispatchSummonSignature =
            "public static bool DispatchSummon(Player caster, SoulState soul, BossMechanicSpec spec)";

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string FileCode(params string[] parts)
        {
            return SourceLockKit.StripComments(ReadSource(parts));
        }

        private static string DispatchSummonBody()
        {
            return SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(ReadSource("src", "BossMechanicRuntime.cs"), DispatchSummonSignature));
        }

        /// <summary>
        /// ① 谓词：整文件零处伴生入口 + 召唤分派体零处 Zone 触发（同槽伴生已废）。
        /// </summary>
        private static bool CompanionRetiredInvariant(string bossRuntimeCode, string dispatchSummonBody)
        {
            return !bossRuntimeCode.Contains("SpawnZoneCompanion")
                && !dispatchSummonBody.Contains("SpawnZoneCompanion")
                && !dispatchSummonBody.Contains("DispatchZone")
                && !dispatchSummonBody.Contains("BossMechanicKind.Zone");
        }

        [Fact]
        public void Summon_NoLongerSpawnsZoneCompanion()
        {
            string code = FileCode("src", "BossMechanicRuntime.cs");
            string body = DispatchSummonBody();

            // 自证提取没拿错体（锚串仍在 = 锁的不是空文本）
            Assert.Contains("BossSummonUnitRuntime.SpawnFor(caster, soul, spec)", body);
            Assert.Contains("return true;", body);

            Assert.True(CompanionRetiredInvariant(code, body),
                "K-zone：S03/S06 召唤不得再伴生毒域/酸域（SpawnZoneCompanion 已删）");
        }

        [Fact]
        public void Summon_ZoneCompanionCallReadded_RealUnitPath_Mutation_IsCaughtByLock()
        {
            string code = FileCode("src", "BossMechanicRuntime.cs");
            string body = DispatchSummonBody();
            string mutatedBody = body.Replace(
                "bool spawned = BossSummonUnitRuntime.SpawnFor(caster, soul, spec);",
                "bool spawned = BossSummonUnitRuntime.SpawnFor(caster, soul, spec);\n                SpawnZoneCompanion(caster, soul);");

            // 自证变异真的发生
            Assert.NotEqual(body, mutatedBody);
            Assert.Contains("SpawnZoneCompanion(caster, soul);", mutatedBody);
            Assert.False(CompanionRetiredInvariant(code, mutatedBody),
                "真单位路径加回 SpawnZoneCompanion 调用必须被锁判红");
        }

        [Fact]
        public void Summon_ZoneCompanionCallReadded_PhantomPath_Mutation_IsCaughtByLock()
        {
            string code = FileCode("src", "BossMechanicRuntime.cs");
            string body = DispatchSummonBody();
            int at = body.LastIndexOf("return true;", StringComparison.Ordinal);
            Assert.True(at > 0, "DispatchSummon 体尾部应仍有 return true;");
            string mutatedBody = body.Substring(0, at) + "SpawnZoneCompanion(caster, soul);\n            " + body.Substring(at);

            Assert.Contains("SpawnZoneCompanion(caster, soul);", mutatedBody);   // 自证变异真的发生
            Assert.DoesNotContain("SpawnZoneCompanion", body);
            Assert.False(CompanionRetiredInvariant(code, mutatedBody),
                "幻影路径加回 SpawnZoneCompanion 调用必须被锁判红");
        }

        [Fact]
        public void Summon_DirectDispatchZoneInSummonPath_Mutation_IsCaughtByLock()
        {
            string code = FileCode("src", "BossMechanicRuntime.cs");
            string body = DispatchSummonBody();
            string mutatedBody = body.Replace(
                "bool spawned = BossSummonUnitRuntime.SpawnFor(caster, soul, spec);",
                "bool spawned = BossSummonUnitRuntime.SpawnFor(caster, soul, spec);\n                DispatchZone(caster, soul, spec);");

            Assert.Contains("DispatchZone(caster, soul, spec);", mutatedBody);   // 自证变异真的发生
            Assert.False(CompanionRetiredInvariant(code, mutatedBody),
                "召唤路径直接触发 DispatchZone 必须被锁判红");
        }

        // ============================================================================================
        // ③ 保留不删（死代码留 A8 清尸波）：Zone 原始零件与机制表条目必须仍在，机制计数 29 不变
        // ============================================================================================

        [Fact]
        public void DeadCode_ZonePartsAndEntriesRetained_MechanicCountStill29()
        {
            string code = FileCode("src", "BossMechanicRuntime.cs");
            string rules = FileCode("src", "Core", "BossMechanicRules.cs");

            // 运行期零件仍在（本单不删）
            Assert.Contains("public static bool DispatchZone(", code);
            Assert.Contains("case BossMechanicKind.Zone:", code);
            Assert.Contains("private static Color ZoneColor(string mechanicKey)", code);
            Assert.Contains("internal static string ZoneDamageType(string mechanicKey)", code);
            Assert.Contains("public sealed class DdBossZone : MonoBehaviour", code);

            // 规则表条目仍在（本单不删，机制计数 29 的来源）
            Assert.Contains("Z(\"S03_zone\")", rules);
            Assert.Contains("Z(\"S06_zone\")", rules);

            // 机制计数 29 不变：S01 1/S02 3/S03 4/S04 4/S05 3/S06 5/S07 2/S08 7
            Assert.Equal(4, BossMechanicRules.MechanicFor("S03").Count);
            Assert.Equal(5, BossMechanicRules.MechanicFor("S06").Count);
            Assert.True(BossMechanicRules.HasMechanic("S03", BossMechanicKind.Zone));
            Assert.True(BossMechanicRules.HasMechanic("S06", BossMechanicKind.Zone));
            int total = 0;
            foreach (string s in new[] { "S01", "S02", "S03", "S04", "S05", "S06", "S07", "S08" })
                total += BossMechanicRules.MechanicFor(s).Count;
            Assert.Equal(29, total);
        }
    }
}
