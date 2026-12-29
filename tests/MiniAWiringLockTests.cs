using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 小机制片 A · 宿主接线锁（源码锁 + 判据单元）
    //
    // tests 只引用 Core，所以宿主侧三件（矿石减重补丁 / 域解散入口 / 开关关闭调用点）
    // 只能靠「读源码文本 + 钉住调用形状」来锁 —— 与 tests/BowNativeWeaponGateTests.cs 同款口径。
    // 判据（谁是本技的域）下沉到 Core 纯函数 `DdEntityLifecycleRules.ShouldRecallOnToggleOff`，
    // 那一支在这里有真正的单元断言。
    // ============================================================================================
    public sealed class MiniAWiringLockTests
    {
        // ---------------------------------------------------------------- 1. 「关闭即解散」判据（Core 纯函数）
        [Theory]
        [InlineData(11, "W03_A08a", 11, "W03_A08a", true)]      // 同一施法者 + 同一技能 ⇒ 解散
        [InlineData(11, "w03_a08a", 11, "W03_A08A", true)]      // 技能 id 大小写不敏感（与计划注册表同口径）
        [InlineData(11, "W03_A08a", 12, "W03_A08a", false)]     // 别人的域不许被我的开关关掉
        [InlineData(11, "W03_A08a", 11, "W21_A08a", false)]     // 同一个人另一个开关技的域不许误杀
        [InlineData(11, "W03_A08a", 11, "", false)]             // 空 toggle id ⇒ 不做事
        [InlineData(11, "", 11, "W03_A08a", false)]             // 无技能身份的域 ⇒ 不做事
        [InlineData(0, "W03_A08a", 0, "W03_A08a", true)]        // id 0 是合法 instance id 取值，按普通相等处理
        public void ShouldRecallOnToggleOff_RequiresBothCasterAndSkillMatch(
            int zoneCasterId, string zoneSkillId, int casterId, string toggleSkillId, bool expected)
        {
            Assert.Equal(expected, DdEntityLifecycleRules.ShouldRecallOnToggleOff(
                zoneCasterId, zoneSkillId, casterId, toggleSkillId));
        }

        [Fact]
        public void ShouldRecallOnToggleOff_NullSkillIdsAreInert()
        {
            Assert.False(DdEntityLifecycleRules.ShouldRecallOnToggleOff(7, null, 7, "W03_A08a"));
            Assert.False(DdEntityLifecycleRules.ShouldRecallOnToggleOff(7, "W03_A08a", 7, null));
        }

        [Fact]
        public void ShouldDespawn_And_ShouldSuspend_KeepTheirOldContract()
        {
            // 域解散是新增的第三条外部信号，既有的「到期/施法者死亡」与「走远挂起」口径不许被顺手改掉
            Assert.True(DdEntityLifecycleRules.ShouldDespawn(10f, 10f, false));
            Assert.False(DdEntityLifecycleRules.ShouldDespawn(9.9f, 10f, false));
            Assert.True(DdEntityLifecycleRules.ShouldDespawn(1f, 999f, true));
            Assert.True(DdEntityLifecycleRules.ShouldSuspend(DdEntityLifecycleRules.SuspendRadiusMeters + 0.1f));
            Assert.False(DdEntityLifecycleRules.ShouldSuspend(DdEntityLifecycleRules.SuspendRadiusMeters));
        }

        // ---------------------------------------------------------------- 2. 域侧：存活表 + 解散入口
        [Fact]
        public void Zone_HasRecallOwnedBy_ThatDestroysThroughTheExistingDestroyPath()
        {
            string zone = ReadSource("src", "SkillPrimitiveComponents.cs");

            Assert.Contains("public static int RecallOwnedBy(Player caster, string skillId)", zone);
            // 判据不许在宿主里自写一份（单源在 Core）
            Assert.Contains("DdEntityLifecycleRules.ShouldRecallOnToggleOff(", zone);
            // 销毁走统一离场出口 zone.BeginFadeAndDestroy()（先让旋转法阵淡出再 Destroy），
            // 内部仍 `Destroy(gameObject)` ⇒ OnDestroy 反注销领域表 / 实体账本 / 烟幕登记（复用既有清理，不另写清账）。
            // [规格同步 · D14/Q2] 旧锁钉的是裸 `UnityEngine.Object.Destroy(zone.gameObject);`，按设计定稿 §10 Q2
            // 「RecallOwnedBy 静态路径改调实例方法 BeginFadeAndDestroy」同批修订（不是放宽：禁回退裸 Destroy 同时钉住）。
            Assert.Contains("zone.BeginFadeAndDestroy();", zone);
            Assert.DoesNotContain("UnityEngine.Object.Destroy(zone.gameObject);", zone);
            Assert.Contains("private void BeginFadeAndDestroy()", zone);
            Assert.Contains("_circle.BeginFade()", zone);
            Assert.Contains("Destroy(gameObject);", zone);
            // 存活表的入表 / 出表两点
            Assert.Contains("s_live.Add(this);", zone);
            Assert.Contains("s_live.Remove(this);", zone);
            // 入表必须在 Init 里（域「从此刻起存在」），出表必须在 OnDestroy 里（任何销毁路径都自然出表）。
            // 锚点必须先切到 DdPersistentZone 自己的类区段：本文件里别的组件也有 Init/OnDestroy 同名成员。
            int classAt = zone.IndexOf("public sealed class DdPersistentZone", StringComparison.Ordinal);
            Assert.True(classAt > 0, "找不到 DdPersistentZone 类定义");
            int classEnd = zone.IndexOf("public static class SkillDashSweep", classAt, StringComparison.Ordinal);
            Assert.True(classEnd > classAt, "找不到 DdPersistentZone 的类尾锚点");
            string body = zone.Substring(classAt, classEnd - classAt);
            int initAt = body.IndexOf("private void Init(", StringComparison.Ordinal);
            int onDestroyAt = body.IndexOf("void OnDestroy()", StringComparison.Ordinal);
            Assert.True(initAt > 0 && onDestroyAt > initAt, "找不到 DdPersistentZone 的 Init / OnDestroy 锚点");
            int addAt = body.IndexOf("s_live.Add(this);", StringComparison.Ordinal);
            int removeAt = body.IndexOf("s_live.Remove(this);", StringComparison.Ordinal);
            Assert.True(addAt > initAt && addAt < onDestroyAt, "s_live.Add 必须落在 Init 内");
            Assert.True(removeAt > onDestroyAt, "s_live.Remove 必须落在 OnDestroy 内");
        }

        // ---------------------------------------------------------------- 3. 开关侧：唯一调用点
        [Fact]
        public void ToggleOff_RecallsZones_FromTheSingleOwnedStatePoint()
        {
            string system = ReadSource("src", "SkillSystem.cs");
            int fnAt = system.IndexOf("private static void RemoveToggleOwnedState(", StringComparison.Ordinal);
            Assert.True(fnAt > 0, "找不到 RemoveToggleOwnedState（开关退态唯一入口被改名/挪走）");
            int nextFnAt = system.IndexOf("/// <summary>", fnAt, StringComparison.Ordinal);
            Assert.True(nextFnAt > fnAt, "找不到 RemoveToggleOwnedState 的结束锚点");
            string body = system.Substring(fnAt, nextFnAt - fnAt);
            // 断言**整句**（含 `player != null` 守卫）：只断言调用名会被
            // `if (player != null && false) DdPersistentZone.RecallOwnedBy(...)` 这种「把调用留在源码里但不执行」
            // 的变异骗过（mini-A 变异 M4 实测抓不到 → 已改成整句锁）。
            Assert.Contains("if (player != null) DdPersistentZone.RecallOwnedBy(player, skillId);", body);

            // 全仓只有两个入口：① RemoveToggleOwnedState（手动关闭与四种强制退出共用）
            // ② 片 4c-3（六审 B-4）：ClearSkillOwnedStateForSoulChange 里按域账本**逐技**拆域
            //    （拍死顺序：先 RecallOwnedBy 触发域结束清理，再清剩余钩子条目）。
            // 两处都在「域活性账本驱动的清场链」上，不是第二份退态路径。
            Assert.Equal(2, CountOfAllSources("DdPersistentZone.RecallOwnedBy("));
        }

        // ---------------------------------------------------------------- 4. 矿石减重：唯一消费点
        [Fact]
        public void OreWeight_PatchHangsOnGetTotalWeightForLocalPlayerInventoryOnly()
        {
            string file = ReadSource("src", "OreWeightRuntime.cs");
            // 挂点：原版重量读出口（超重判定 / 自动拾取 / 重量 UI 三者的公共入口）
            Assert.Contains("[HarmonyPatch(typeof(Inventory), \"GetTotalWeight\")]", file);
            // 只作用本机玩家背包：别人的背包 / 箱子 / 推车必须原样
            Assert.Contains("Player.m_localPlayer", file);
            Assert.Contains("ReferenceEquals(p.GetInventory(), __instance)", file);
            // 算术与白名单单源在 Core，宿主不留第二份判据
            Assert.Contains("OreWeightRules.EffectivePct(", file);
            Assert.Contains("OreWeightRules.ComputeReducedTotal(", file);
            Assert.Contains("OreWeightRules.IsOreItem(", file);
            // 取值走账本（DdBuffs.Get），不允许宿主自己缓存一份时长
            Assert.Contains("DdBuffs.Get(soul, StatusStat.OreWeightPct)", file);
            // 单一消费点：宿主里只有本文件读这个 stat（Core 侧词表/状态格不算宿主消费）
            Assert.Equal(1, CountOf(file, "StatusStat.OreWeightPct"));
            Assert.Equal(1, CountOfHostSources("StatusStat.OreWeightPct") - CountOfCoreSources("StatusStat.OreWeightPct"));
        }

        [Fact]
        public void OreWeight_HasNoSecondWeightFormulaElsewhere()
        {
            // 矿石重量减免的算术只许出现在 Core 一处：宿主若自写一份，超重判定与 HUD 会立刻漂移
            Assert.Equal(1, CountOfAllSources("OreWeightRules.ComputeReducedTotal("));
            Assert.Equal(1, CountOfAllSources("OreWeightRules.IsOreItem("));
        }

        // ---------------------------------------------------------------- 工具
        private static int CountOfCoreSources(string needle)
        {
            return CountOfAllSources(needle, Path.Combine("src", "Core"));
        }

        private static int CountOfHostSources(string needle)
        {
            return CountOfAllSources(needle, "src");
        }

        private static int CountOfAllSources(string needle)
        {
            return CountOfAllSources(needle, "src");
        }

        private static int CountOfAllSources(string needle, string relativeRoot)
        {
            int total = 0;
            string root = Path.Combine(RepoRoot(), relativeRoot);
            foreach (string path in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                if (path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
                if (path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)) continue;
                total += CountOf(File.ReadAllText(path, Encoding.UTF8), needle);
            }
            return total;
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, at = 0;
            while (true)
            {
                at = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                at += needle.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源码：" + path);
            return File.ReadAllText(path, Encoding.UTF8);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
