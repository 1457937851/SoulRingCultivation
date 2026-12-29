using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// G36（13 单范围 6）实体句柄权威 · 源码锁（仿 SkillEntityParamsTests 的 ReadSource 范式）：
    ///  接线成对 / 唯一写入口 / 二次按拦截位置与冷却守卫 / 冻结接线 / 零 RPC 零 ZDO 键（防 L2 偷跑）。
    /// 契约：.scratch/m8-custom-soul-skill-platform/g36-entity-handle-authority-design.md §8.1 源码锁 11~17。
    /// </summary>
    public sealed class DdEntityHandleWiringTests
    {
        // ============================================================================================
        // 11. 域/陷阱：Init 登记 + OnDestroy 注销成对；领域登记注销并列不合并
        // ============================================================================================

        [Fact]
        public void Wiring_ZoneRegisterAndUnregisterArePaired()
        {
            string zone = ReadSource("src", "SkillPrimitiveComponents.cs");
            Assert.Contains("DdEntityHandleRuntime.Register(", zone);
            Assert.Contains("DdEntityHandleRuntime.Unregister(_handle)", zone);
            // R3a2：领域标签登记表（DdFieldRuntime）随 field_tag/field_finisher 两键整删 ⇒
            // 域组件只剩实体账本这一条成对路径（不再是「两条并列注销」）。
            Assert.DoesNotContain("DdFieldRuntime.", zone);
        }

        // ============================================================================================
        // 12. 召唤幻影：同样成对
        // ============================================================================================

        [Fact]
        public void Wiring_SummonPhantomRegisterAndUnregisterArePaired()
        {
            string boss = ReadSource("src", "BossMechanicRuntime.cs");
            Assert.Contains("DdEntityHandleRuntime.Register(", boss);
            Assert.Contains("DdEntityHandleRuntime.Unregister(_handle)", boss);
        }

        // ============================================================================================
        // 13. ResetOnExitWorld 挂账本清理（防「写了没人调」）
        // ============================================================================================

        [Fact]
        public void Wiring_ResetOnExitWorldClearsEntityLedger()
        {
            string sys = ReadSource("src", "SkillSystem.cs");
            Assert.Contains("DdEntityHandleRuntime.ResetOnExitWorld()", sys);
        }

        // ============================================================================================
        // 14. 二次按拦截：受 cooldownRemaining > 0 守卫、位于充能检查之前（防吞合法施放/放错位置）
        // ============================================================================================


        [Fact]
        public void Wiring_RecastMasterSwitchOffUntil09ParamLands()
        {
            // P1-2（尘拍板方案 A）：能力就绪但不置活（零玩法变化）——常量必须为 false；
            // 只允许 09 片落 op_detonate 参数时删除本常量并同步删除本测试。
            string runtime = ReadSource("src", "DdEntityHandleRuntime.cs");
            Assert.Contains("private static readonly bool RecastEnabled = false;", runtime);
            Assert.Contains("if (!RecastEnabled) return false;", runtime);
        }

        // ============================================================================================
        // 15. 零 InvokeRoutedRPC / 零新 ZDO 键（L2 冻结不接线：防服务器假校验偷跑）
        // ============================================================================================

        [Fact]
        public void Wiring_NoRpcNoZdoKeysInEntityHandleLayers()
        {
            string core = ReadSource("src", "Core", "DdEntityHandleCore.cs");
            string runtime = ReadSource("src", "DdEntityHandleRuntime.cs");
            Assert.DoesNotContain("InvokeRoutedRPC", core);
            Assert.DoesNotContain("InvokeRoutedRPC", runtime);
            Assert.DoesNotContain("zdo.Set", core);
            Assert.DoesNotContain("zdo.Set", runtime);
            Assert.DoesNotContain("ZRoutedRpc", core);
            Assert.DoesNotContain("ZRoutedRpc", runtime);
        }

        // ============================================================================================
        // 16. 账本写入只出现在 DdEntityHandleRuntime（单一写入口，其余代码只读）
        // ============================================================================================

        [Fact]
        public void Wiring_LedgerWriteOnlyInRuntime()
        {
            string srcDir = Path.Combine(RepoRoot(), "src");
            string[] files = Directory.GetFiles(srcDir, "*.cs", SearchOption.AllDirectories);
            var offenders = new List<string>();
            foreach (string f in files)
            {
                string fileName = Path.GetFileName(f);
                string dir = Path.GetDirectoryName(f) ?? "";
                if (dir.IndexOf("obj", StringComparison.OrdinalIgnoreCase) >= 0
                    || dir.IndexOf("bin", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (fileName == "DdEntityHandleRuntime.cs" || fileName == "DdEntityHandleCore.cs") continue;
                string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(f));
                if (text.Contains("_ledger.") || text.Contains("new DdEntityLedger")) offenders.Add(f);
            }
            Assert.True(offenders.Count == 0,
                "账本对象只允许 DdEntityHandleRuntime 持有/写入，违规文件：" + string.Join(", ", offenders));

            string runtime = ReadSource("src", "DdEntityHandleRuntime.cs");
            Assert.Contains("private static readonly DdEntityLedger s_ledger", runtime);
            Assert.Equal(1, CountOccurrences(runtime, "s_ledger.Register"));
        }

        // ============================================================================================
        // 17. 域/陷阱/幻影三个 Update 都接冻结（防 R2 缺陷只修一半）；销毁判定优先于挂起
        // ============================================================================================

        [Fact]
        public void Wiring_ZoneAndPhantomUpdateSuspendGuarded_DespawnFirst()
        {
            string zone = ReadSource("src", "SkillPrimitiveComponents.cs");
            string boss = ReadSource("src", "BossMechanicRuntime.cs");
            Assert.Contains("DdEntityLifecycleRules.ShouldSuspend", zone);
            Assert.Contains("DdEntityLifecycleRules.ShouldSuspend", boss);

            // 到期/死亡优先于挂起：DdPersistentZone.Update 里 ShouldDespawn 先于 ShouldSuspend
            int iDespawn = zone.IndexOf("DdEntityLifecycleRules.ShouldDespawn", StringComparison.Ordinal);
            int iSuspend = zone.IndexOf("DdEntityLifecycleRules.ShouldSuspend", StringComparison.Ordinal);
            Assert.True(iDespawn >= 0 && iSuspend >= 0 && iDespawn < iSuspend,
                "域的销毁判定必须在挂起判定之前（到期优先于挂起）");
            int bDespawn = boss.IndexOf("DdEntityLifecycleRules.ShouldDespawn", StringComparison.Ordinal);
            int bSuspend = boss.IndexOf("DdEntityLifecycleRules.ShouldSuspend", StringComparison.Ordinal);
            Assert.True(bDespawn >= 0 && bSuspend >= 0 && bDespawn < bSuspend,
                "幻影的销毁判定必须在挂起判定之前（到期优先于挂起）");
        }

        // ---------------- 工具 ----------------

        private static int CountOccurrences(string text, string needle)
        {
            int n = 0;
            int idx = 0;
            while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
            {
                n++;
                idx += needle.Length;
            }
            return n;
        }

        private static string ReadSource(params string[] relativeParts)
        {
            string relative = string.Join("/", relativeParts);
            string path = Path.Combine(RepoRoot(), relative.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
