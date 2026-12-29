using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 4c-3 ③：**处决执行器接受面（B20 并集）** + **关域清理链** + **手动关入口 C2** + 工坊账本逐技 API。
    ///
    /// 锁面：
    ///   · 处决窗口旁表接受面取并集 (toggle∧finisher)∨(finisher∧zone)：v4 toggle 层不重建，
    ///     只认 toggle 会让斩马（W05_A02a zone 投送）掉登记；
    ///   · EvaluateForOwner 经双源门面自动含域条目（4a-1R 已把即死并入 damage.execute 属性 ⇒
    ///     本层只查旁表 + 账本，零第二份血量公式，即死单源仍是 SkillFinisherRules）；
    ///   · 清理链（CleanupSkillOwnedState）= 前缀/empower/redirect + 域解散 + 按本技 flag 名清 + 工坊逐技移除；
    ///   · 手动关域入口（C2）：v4 无 extras.toggle ⇒ 只留 0.4s 越切守卫 + 清理链，禁发明 off_cd_ratio/min_on。
    ///
    /// 集合：账本是进程级静态表 ⇒ StaticRuntimeState。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class ZoneToggleOffAndFinisherLockTests : IDisposable
    {
        public void Dispose()
        {
            SkillToggleRuntime.ClearAll();
            SkillToggleRuntime.ClearExitRecords();
            SkillToggleFinisherRegistry.Clear();
            SkillZoneActivityRuntime.ClearAll();
            CraftWorkshopLedger.ClearAll();
        }

        // ============================================================================================
        // 一、处决执行器接受面（B20 并集）
        // ============================================================================================

        [Fact]
        public void Registry_AcceptsZoneCarrierWithoutToggle()
        {
            var defs = new List<SkillDefV3>
            {
                Def("CUST_ZONE_FIN", SkillDelivery.PersistentZone, toggle: false, finisher: true),
                Def("CUST_INST_FIN", SkillDelivery.Instant, toggle: false, finisher: true),   // 非 zone 非 toggle：不收
                Def("CUST_TOGGLE_FIN", SkillDelivery.Instant, toggle: true, finisher: true),  // v3 真 toggle：仍收
                Def("CUST_ZONE_NOFIN", SkillDelivery.PersistentZone, toggle: false, finisher: false),
            };

            Assert.Equal(2, SkillToggleFinisherRegistry.Register(defs, new List<string>()));
            SkillToggleFinisherWindow win;
            Assert.True(SkillToggleFinisherRegistry.TryGet("CUST_ZONE_FIN", out win));
            Assert.False(SkillToggleFinisherRegistry.TryGet("CUST_INST_FIN", out win));
            Assert.True(SkillToggleFinisherRegistry.TryGet("CUST_TOGGLE_FIN", out win));
            Assert.False(SkillToggleFinisherRegistry.TryGet("CUST_ZONE_NOFIN", out win));
        }

        [Fact]
        public void EvaluateForOwner_SeesZoneActivity()
        {
            // 斩马的 v4 形态：无 toggle、zone 载体、窗口来自 damage.execute 属性（适配器合成）
            Assert.Equal(1, SkillToggleFinisherRegistry.Register(
                new List<SkillDefV3> { Def("CUST_ZONE_FIN", SkillDelivery.PersistentZone, toggle: false, finisher: true) },
                new List<string>()));

            const int owner = 9001;
            // 没开域 ⇒ 零判定
            Assert.False(SkillToggleFinisherRules.EvaluateForOwner(owner, 100f, 10f, 100f, false).Active);

            // 域活性账本有条目（= v4 的「开关开着」）⇒ 窗口生效
            Assert.True(SkillZoneActivityRuntime.Enter(owner, "CUST_ZONE_FIN", 5, "W05", 100f, SkillZoneActivitySource.Zone, 42));
            // 数值配置批 a2（spec §20 E1/E12）：定义阈值 0.3 在**群体形态**（zone 载体）上被运行期钳到 cfg 群体帽 0.1，
            // 而触发判据是「HP/MaxHP 严格小于阈值」⇒ 夹具取 5% 才落在帽内（10% 恰等于帽值不再触发 = 钳制生效的副作用）。
            SkillToggleFinisherHit hit = SkillToggleFinisherRules.EvaluateForOwner(owner, 150f, 5f, 100f, false);
            Assert.True(hit.Active);
            Assert.True(hit.Execute);                       // 数据声明了 execute ∧ 触发成立
            Assert.Equal("CUST_ZONE_FIN", hit.SkillId);
            Assert.Equal(2f, hit.Factor);

            // 域结束 ⇒ 窗口同步失效（零额外清场代码）
            Assert.True(SkillZoneActivityRuntime.Exit(owner, "CUST_ZONE_FIN", 0));
            Assert.False(SkillToggleFinisherRules.EvaluateForOwner(owner, 150f, 5f, 100f, false).Active);
        }

        // ============================================================================================
        // 二、工坊能力账本逐技移除（C 级七审④）
        // ============================================================================================

        [Fact]
        public void CraftLedger_RemoveBySkill_OnlyThatSkill()
        {
            Assert.True(SkillToggleRuntime.Enter(7, "CUST_A", 1, "W16", 100f));
            Assert.True(SkillToggleRuntime.Enter(7, "CUST_B", 2, "W16", 100f));
            Assert.True(CraftWorkshopLedger.Register(7, CraftFeature.NoStation, "CUST_A", 1f, 100f));
            Assert.True(CraftWorkshopLedger.Register(7, CraftFeature.InstantCraft, "CUST_B", 1f, 100f));

            Assert.Equal(1, CraftWorkshopLedger.RemoveBySkill(7, "CUST_A"));
            Assert.False(CraftWorkshopLedger.IsOn(7, CraftFeature.NoStation, 101f));
            Assert.True(CraftWorkshopLedger.IsOn(7, CraftFeature.InstantCraft, 101f));

            Assert.Equal(0, CraftWorkshopLedger.RemoveBySkill(7, "CUST_A"));   // 幂等
            Assert.Equal(0, CraftWorkshopLedger.RemoveBySkill(7, ""));         // 空 id 不误删
            Assert.Equal(1, CraftWorkshopLedger.Count);
        }

        [Fact]
        public void CraftLedger_ClearOwnerStillWholeOwner()
        {
            Assert.True(SkillToggleRuntime.Enter(8, "CUST_A", 1, "W16", 100f));
            Assert.True(SkillToggleRuntime.Enter(8, "CUST_B", 2, "W16", 100f));
            Assert.True(CraftWorkshopLedger.Register(8, CraftFeature.NoStation, "CUST_A", 1f, 100f));
            Assert.True(CraftWorkshopLedger.Register(8, CraftFeature.InstantCraft, "CUST_B", 1f, 100f));
            Assert.Equal(2, CraftWorkshopLedger.ClearOwner(8));
            Assert.Equal(0, CraftWorkshopLedger.Count);
        }

        // ============================================================================================
        // 三、宿主面锁：清理链 / 手动关域入口
        // ============================================================================================

        [Fact]
        public void Lock_CleanupChainCoversFlagsAndCraftLedger()
        {
            string src = Read("src/SkillSystem.cs");
            string body = SourceLockKit.ExtractMethodBodyCode(src, "internal static void CleanupSkillOwnedState");
            Assert.Contains("RemoveToggleOwnedState(player, soul, skillId);", body, StringComparison.Ordinal);
            Assert.Contains("SkillPrimitiveRunner.TryGetPlan(skillId, out plan)", body, StringComparison.Ordinal);
            Assert.Contains("SkillPayloadKind.SetCooldownOrFlag", body, StringComparison.Ordinal);
            Assert.Contains("SkillPrimitiveRunner.ClearFlag(soul, p.FlagRaw);", body, StringComparison.Ordinal);
            Assert.Contains("CraftWorkshopLedger.RemoveBySkill(player.GetInstanceID(), skillId)", body, StringComparison.Ordinal);
            // 六审 B21：禁无差别全清（会误伤他技的瞬态门）
            Assert.DoesNotContain("ClearFlags(", body, StringComparison.Ordinal);
        }

        [Fact]
        public void Lock_SingleFlagClearApiExists()
        {
            string runner = Read("src/SkillPrimitiveRunner.cs");
            string body = SourceLockKit.ExtractMethodBody(runner, "public static void ClearFlag(SoulState soul, string flag)");
            Assert.Contains("map.Remove(flag.Trim());", body, StringComparison.Ordinal);
        }

        [Fact]
        public void Lock_ZoneToggleOffEntryHonorsGuardAndCleanup()
        {
            string src = Read("src/SkillSystem.cs");
            string body = SourceLockKit.ExtractMethodBodyCode(src, "private static bool TryHandleZoneToggleOff");
            Assert.Contains("SkillZoneActivityRuntime.TryGet(ownerId, skillId, out state)", body, StringComparison.Ordinal);
            Assert.Contains("!SkillToggleRules.ShouldAllowOff(onSeconds, 0f)", body, StringComparison.Ordinal);
            Assert.Contains("CleanupSkillOwnedState(player, soul, skillId);", body, StringComparison.Ordinal);
            Assert.Contains("SkillZoneActivityRuntime.Exit(ownerId, skillId, 0)", body, StringComparison.Ordinal);
            Assert.Contains("SkillToggleExitReason.Manual", body, StringComparison.Ordinal);
            // v4 无 toggle 配置 ⇒ 仍禁发明退 CD / min_on 数据（旧「退剩余 CD×ratio」口径不进本入口）
            Assert.DoesNotContain("SetCooldownAfterCdr", body, StringComparison.Ordinal);
            Assert.DoesNotContain("RefundSeconds", body, StringComparison.Ordinal);
            // 尘 2026-12-21 拍板 A（新口径同步）：手动关域写**完整 CD**（经单源写点 ApplyToggleEndCooldown，
            // 内部 soul.SetCooldown 吃 CDR+精调乘区 + ApplyCooldownGroup 同口径）
            Assert.Contains("ApplyToggleEndCooldown(soul, plan, state.Order, SkillToggleExitReason.Manual);", body, StringComparison.Ordinal);
        }

        [Fact]
        public void Lock_ToggleOffDelegatesToZoneEntry()
        {
            string src = Read("src/SkillSystem.cs");
            string body = SourceLockKit.ExtractMethodBodyCode(src, "private static bool TryHandleToggleOff");
            // 两条 path 都要能落到关域入口：① 无 extras.toggle（v4 zone 载体）② 真 toggle 未开
            Assert.Equal(2, Count(body, "return TryHandleZoneToggleOff(soul, player, plan, displayName, out castStarted);"));
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================

        private static SkillDefV3 Def(string id, SkillDelivery delivery, bool toggle, bool finisher)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = id,
                WuhunId = "W05",
                Name = "斩马",
                School = "强攻",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = delivery,
                Payloads = new List<SkillDefPayloadV3>()
            };
            if (toggle)
            {
                def.Toggle = new SkillDefToggleV3
                {
                    Enabled = true,
                    DrainPerSec = 0.5f,
                    DrainResource = SkillResourceKind.Spirit
                };
            }
            if (finisher)
            {
                def.FinisherWindow = new SkillDefFinisherWindowV3
                {
                    Enabled = true,
                    Trigger = SkillFinisherTrigger.LowHp,
                    HpThreshold = 0.3f,
                    Multiplier = 2f,
                    Execute = true
                };
            }
            return def;
        }

        private static int Count(string text, string needle)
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

        private static string Read(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "源码文件缺失：" + path);
            return File.ReadAllText(path);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
