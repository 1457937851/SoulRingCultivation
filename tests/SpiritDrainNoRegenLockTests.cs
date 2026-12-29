using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 持续扣魂停回（尘拍板 2026-12-27「持续扣除魂力的时候，魂力不能回复」）· 源码锁。
    ///
    /// 口径三条：
    ///   ① 「持续扣魂」= 开关/领域每秒魂力 drain（魂力维：领域 drain_spirit_pct / 开关 drain / 钩子区 drain_spirit_pct）
    ///      ＋ 引导技按住扣魂（spirit_drain_per_sec 逐拍 / 飞剑按把 / 斧刃风暴逐 pulse）；
    ///      **一次性施放消耗 cost_spirit（普通首扣 / 引导首扣 holdCost / 造食 / 武器每发 / 空中跳）不算**；
    ///   ② 只停宿主唯一自动回魂线（DouluoDalu.cs Update）；其它回魂通道照旧；SpiritRegenPerSecond getter 不动；
    ///   ③ 完全停（=0，不打折不 ×0.5）；状态结束显式 Clear（尾巴 0 帧）。
    ///
    /// 本锁钉住：
    ///   A. 回魂点接持续扣魂门（查 Core 单源 SpiritDrainRuntime.IsDraining），规则在 Core SpiritRules 单源；
    ///   B. getter 三个属性不含持续扣魂状态（面板/探针显示原值）；
    ///   C. 两条 drain 通道（开关/领域 + 引导）的每个真正扣魂点都落 SpiritDrainRuntime 账，且生命周期结束点显式 Clear；
    ///   D. 一次性 cost_spirit 点不落账（含 SpendSpirit 本体 / CastSkill 首扣）。
    /// 预留口子：若将来尘拍板把某类扣魂新增/剔除（例如武器每发射击也算持续），须按新口径同步本锁与落账点。
    /// </summary>
    public sealed class SpiritDrainNoRegenLockTests
    {
        [Fact]
        public void AutoRegenSite_QueriesCoreDrainLedger_AndCoreRuleIsSingleSource()
        {
            string dll = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));

            // 回魂点：查 Core 单源账本 + 调 Core 门面（两行必须同时在）
            Assert.Contains("bool sustainedDrainActive = SpiritDrainRuntime.IsDraining(player.GetInstanceID(), Time.time);", dll);
            Assert.Contains(
                "soul.Spirit = Mathf.Min(soul.SpiritMax, soul.Spirit + SpiritRules.AutoRegenPerSecondWithDrainGate(soul.SpiritRegenBasePerSecond, soul.SpiritRegenFlatPerSecond, inCombat, sustainedDrainActive) * Time.deltaTime);",
                dll);
            Assert.Equal(1, CountOf(dll, "SpiritDrainRuntime.IsDraining("));
            Assert.Equal(1, CountOf(dll, "SpiritRules.AutoRegenPerSecondWithDrainGate("));
            // 宿主只读账本，不自己落账/清账（落账/清账只在各扣魂源与生命周期点）
            Assert.Equal(0, CountOf(dll, "SpiritDrainRuntime.Note("));
            Assert.Equal(0, CountOf(dll, "SpiritDrainRuntime.Clear("));
            // 宿主不得自己判 0（停回判定只在 Core 单源）
            Assert.DoesNotContain("sustainedDrainActive ? 0f", dll);
            Assert.DoesNotContain("sustainedDrainActive) 0f", dll);

            // Core 纯规则单源
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "SpiritRules.cs"));
            Assert.Contains("public static bool AutoRegenAllowedWhileDraining(bool sustainedDrainActive)", core);
            Assert.Contains("public static float AutoRegenPerSecondWithDrainGate(float basePerSecond, float flatPerSecond, bool inCombat, bool sustainedDrainActive)", core);
            Assert.Contains("if (!AutoRegenAllowedWhileDraining(sustainedDrainActive)) return 0f;", core);
            Assert.Contains("return CombatAutoRegenPerSecond(basePerSecond, flatPerSecond, inCombat);", core);

            // 全 src 扫描：门面/纯规则只在 SpiritRules.cs 定义 + 宿主回魂点调用（无第二份副本）
            var gateHits = new List<string>();
            var ruleHits = new List<string>();
            foreach (string file in EnumerateSourceFiles(Path.Combine(RepoRoot(), "src")))
            {
                string code = SourceLockKit.StripComments(File.ReadAllText(file));
                string rel = file.Substring(RepoRoot().Length + 1).Replace('\\', '/');
                int g = CountOf(code, "AutoRegenPerSecondWithDrainGate");
                if (g > 0) gateHits.Add(rel + "#" + g);
                int r = CountOf(code, "AutoRegenAllowedWhileDraining");
                if (r > 0) ruleHits.Add(rel + "#" + r);
            }
            gateHits.Sort(StringComparer.Ordinal);
            ruleHits.Sort(StringComparer.Ordinal);
            Assert.Equal(new[] { "src/Core/SpiritRules.cs#1", "src/DouluoDalu.cs#1" }, gateHits.ToArray());
            Assert.Equal(new[] { "src/Core/SpiritRules.cs#2" }, ruleHits.ToArray());
        }

        [Fact]
        public void SpiritRegenGetters_DoNotConsultSustainedDrainState()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));
            foreach (string sig in new[] { "public float SpiritRegenPerSecond", "public float SpiritRegenBasePerSecond", "public float SpiritRegenFlatPerSecond" })
            {
                string body = SourceLockKit.ExtractMethodBody(code, sig);
                Assert.DoesNotContain("SpiritDrainRuntime", body);
                Assert.DoesNotContain("IsDraining", body);
                Assert.DoesNotContain("DrainGate", body);
                Assert.DoesNotContain("AutoRegenAllowedWhileDraining", body);
                Assert.DoesNotContain("sustainedDrainActive", body);
            }
        }

        [Fact]
        public void ZoneDrainSite_Notes_AndAllExitPathsClear()
        {
            string zone = SourceLockKit.StripComments(ReadSource("src", "SkillPrimitiveComponents.cs"));

            // 领域 drain 扣魂点（ChargeDrainTick 魂力分支）落账：紧跟魂力实扣、只在 cost>0 的真扣分支里
            string charge = SourceLockKit.ExtractMethodBody(zone, "private bool ChargeDrainTick()");
            Assert.Contains("soul.Spirit -= cost;", charge);
            Assert.Contains("SpiritDrainRuntime.Note(CasterInstanceId, ZoneDrainKey, Time.time, 1f);", charge);
            int deductAt = charge.IndexOf("soul.Spirit -= cost;", StringComparison.Ordinal);
            int noteAt = charge.IndexOf("SpiritDrainRuntime.Note(CasterInstanceId, ZoneDrainKey, Time.time, 1f);", StringComparison.Ordinal);
            Assert.True(noteAt > deductAt, "领域 drain 落账必须在魂力实扣之后");
            // 全文件只有这一个落账点（纯扣血/体力不落账：Note 不在 hp/stamina 分支里）
            Assert.Equal(1, CountOf(zone, "SpiritDrainRuntime.Note("));

            // 结束显式清账：统一出口 BeginFadeAndDestroy（手动关/到期/RecallOwnedBy）与 OnDestroy（任何销毁路径）
            Assert.Contains("ClearSpiritDrain();", SourceLockKit.ExtractMethodBody(zone, "private void BeginFadeAndDestroy()"));
            int zoneClass = zone.IndexOf("public sealed class DdPersistentZone", StringComparison.Ordinal);
            Assert.True(zoneClass > 0, "找不到 DdPersistentZone 类锚");
            string onDestroy = SourceLockKit.ExtractMethodBody(zone, "void OnDestroy()", zoneClass);
            Assert.Contains("ClearSpiritDrain();", onDestroy);
            string clear = SourceLockKit.ExtractMethodBody(zone, "private void ClearSpiritDrain()");
            Assert.Contains("SpiritDrainRuntime.Clear(CasterInstanceId, ZoneDrainKey);", clear);
            Assert.Contains("private string ZoneDrainKey { get { return \"zone:\" + GetInstanceID(); } }", zone);
        }

        [Fact]
        public void PrimitiveChannelDrainSite_Notes_AndBaseLifecycleClears()
        {
            // 引导逐拍扣魂（DdPrimitiveChannel HitTick 分支）落账
            string prim = SourceLockKit.StripComments(ReadSource("src", "DdPrimitiveChannel.cs"));
            string update = SourceLockKit.ExtractMethodBody(prim, "void Update()");
            Assert.Contains("soul.Spirit -= pulseCost;", update);
            Assert.Contains("NoteOngoingSpiritDrain(_sm.TickInterval);", update);
            int deductAt = update.IndexOf("soul.Spirit -= pulseCost;", StringComparison.Ordinal);
            int noteAt = update.IndexOf("NoteOngoingSpiritDrain(_sm.TickInterval);", StringComparison.Ordinal);
            Assert.True(noteAt > deductAt, "引导逐拍落账必须在魂力实扣之后");
            Assert.Equal(1, CountOf(prim, "NoteOngoingSpiritDrain("));
            // 引导首扣（holdCost）在 SkillSystem.CastSkill，不落账（另见 OneShotCastCost 锁）

            // 飞剑按把扣魂 + 斧刃风暴逐 pulse 落账（SkillProjectiles.cs 的两个引导子类）
            string proj = SourceLockKit.StripComments(ReadSource("src", "SkillProjectiles.cs"));
            string swords = ExtractClassUpdate(proj, "public class DdChargedSwords");
            Assert.Contains("soul.Spirit -= drainCost;", swords);
            Assert.Contains("NoteOngoingSpiritDrain(ResolveTickInterval());", swords);
            int sdAt = swords.IndexOf("soul.Spirit -= drainCost;", StringComparison.Ordinal);
            int snAt = swords.IndexOf("NoteOngoingSpiritDrain(ResolveTickInterval());", StringComparison.Ordinal);
            Assert.True(snAt > sdAt, "飞剑按把落账必须在魂力实扣之后");

            string whirl = ExtractClassUpdate(proj, "public class DdWhirlwindChannel");
            Assert.Contains("soul.Spirit -= cost;", whirl);
            Assert.Contains("NoteOngoingSpiritDrain(0.5f);", whirl);
            int wdAt = whirl.IndexOf("soul.Spirit -= cost;", StringComparison.Ordinal);
            int wnAt = whirl.IndexOf("NoteOngoingSpiritDrain(0.5f);", StringComparison.Ordinal);
            Assert.True(wnAt > wdAt, "斧刃风暴落账必须在魂力实扣之后");

            // 引导基类：唯一落账口（SpiritDrainRuntime.Note 全文件仅此 1 处）+ 结束三路径显式清账
            Assert.Equal(1, CountOf(proj, "SpiritDrainRuntime.Note("));
            string noteHelper = SourceLockKit.ExtractMethodBody(proj, "protected void NoteOngoingSpiritDrain(float tickIntervalSeconds)");
            Assert.Contains("SpiritDrainRuntime.Note(_spiritDrainOwnerId, \"channel:\" + GetInstanceID(), Time.time, tickIntervalSeconds);", noteHelper);
            Assert.Contains("protected void ClearOngoingSpiritDrain()", proj);
            string releaseBody = SourceLockKit.ExtractMethodBody(proj, "public virtual void Release()");
            Assert.Contains("ClearOngoingSpiritDrain();", releaseBody);
            string cancelBody = SourceLockKit.ExtractMethodBody(proj, "public virtual void Cancel()");
            Assert.Contains("ClearOngoingSpiritDrain();", cancelBody);
            string baseOnDestroy = SourceLockKit.ExtractMethodBody(proj, "protected virtual void OnDestroy()");
            Assert.Contains("ClearOngoingSpiritDrain();", baseOnDestroy);
            Assert.Equal(1, CountOf(proj, "SpiritDrainRuntime.Clear("));
        }

        [Fact]
        public void ToggleAndHookDrainSites_Note_AndExitPathsClear()
        {
            string sys = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));

            // ① 开关技每秒魂力 drain（PayToggleDrain 魂力分支）
            string payToggle = SourceLockKit.ExtractMethodBody(sys, "private static void PayToggleDrain(Player player, SoulState soul, string skillId, SkillResourceKind resource, float amount)");
            Assert.Contains("soul.Spirit = Mathf.Max(0f, soul.Spirit - amount);", payToggle);
            Assert.Contains("SpiritDrainRuntime.Note(player.GetInstanceID(), \"toggle:\" + (skillId ?? \"\"), Time.time, SkillToggleRules.DrainTickSeconds);", payToggle);
            int tDeduct = payToggle.IndexOf("soul.Spirit = Mathf.Max(0f, soul.Spirit - amount);", StringComparison.Ordinal);
            int tNote = payToggle.IndexOf("SpiritDrainRuntime.Note(", StringComparison.Ordinal);
            Assert.True(tNote > tDeduct, "开关 drain 落账必须在魂力实扣之后");
            // 调用点传了 skillId（键的一部分）
            Assert.Contains("PayToggleDrain(player, soul, snap.SkillId, spec.DrainResource, SkillToggleRules.DrainTickCost(spec.DrainPerSec, chargedSeconds));", sys);

            // ② 钩子区每秒魂力 drain（PayHookZoneDrain 魂力分支）
            string payHook = SourceLockKit.ExtractMethodBody(sys, "private static bool PayHookZoneDrain(Player player, SoulState soul, SkillZoneActivitySnapshot snap, float chargedSeconds)");
            Assert.Contains("SpiritDrainRuntime.Note(player.GetInstanceID(), \"hook:\" + (snap.SkillId ?? \"\"), Time.time, SkillToggleRules.DrainTickSeconds);", payHook);
            int hDeduct = payHook.IndexOf("soul.Spirit -= cost;", StringComparison.Ordinal);
            int hNote = payHook.IndexOf("SpiritDrainRuntime.Note(", StringComparison.Ordinal);
            Assert.True(hNote > hDeduct, "钩子区 drain 落账必须在魂力实扣之后");

            // 全文件恰 2 个落账点（其它任何扣魂点都不得落账）
            Assert.Equal(2, CountOf(sys, "SpiritDrainRuntime.Note("));

            // 结束路径显式清账：强制退出 / 手动关开关 / 钩子条目结束 / 手动关域 / 换魂 / 退世界
            string forceExit = SourceLockKit.ExtractMethodBody(sys, "private static void ForceExitToggle(Player player, SoulState soul, string skillId, SkillToggleExitReason reason)");
            Assert.Contains("SpiritDrainRuntime.Clear(player.GetInstanceID(), \"toggle:\" + (skillId ?? \"\"));", forceExit);
            string hookEnd = SourceLockKit.ExtractMethodBody(sys, "private static void EndHookZoneActivity(Player player, SoulState soul, string skillId, SkillToggleExitReason reason)");
            Assert.Contains("SpiritDrainRuntime.Clear(ownerId, \"hook:\" + (skillId ?? \"\"));", hookEnd);
            // 手动关开关（TryHandleToggleOff）与手动关域（TryHandleZoneToggleOff）——按所在方法体断
            string toggleOff = SourceLockKit.ExtractMethodBody(sys, "private static bool TryHandleToggleOff(");
            Assert.Contains("SpiritDrainRuntime.Clear(ownerId, \"toggle:\" + (skillId ?? \"\"));", toggleOff);
            string zoneOff = SourceLockKit.ExtractMethodBody(sys, "private static bool TryHandleZoneToggleOff(");
            Assert.Contains("SpiritDrainRuntime.Clear(ownerId, \"hook:\" + (skillId ?? \"\"));", zoneOff);
            // 换魂整清 + 退世界/重生整清
            string soulChange = SourceLockKit.ExtractMethodBody(sys, "internal static void ClearSkillOwnedStateForSoulChange(Player player, SoulState soul)");
            Assert.Contains("SpiritDrainRuntime.ClearOwner(ownerId);", soulChange);
            string resetWorld = SourceLockKit.ExtractMethodBody(sys, "public static void ResetOnExitWorld(Player player)");
            Assert.Contains("SpiritDrainRuntime.ClearAll();", resetWorld);
        }

        [Fact]
        public void OneShotCostSpirit_IsNotCountedAsSustainedDrain()
        {
            string sys = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));

            // SpendSpirit 本体（弓弩每发 / 法杖每发 / 引导逐拍计价走它，但它本身不是落账口）
            string spend = SourceLockKit.ExtractMethodBody(sys, "public static float SpendSpirit(SoulState soul, float baseCost)");
            Assert.DoesNotContain("SpiritDrainRuntime", spend);

            // CastSkill 整段（普通首扣 castCost / 引导首扣 holdCost / 造食魂耗 / 地图选点退费）都不得落账
            string cast = SourceLockKit.ExtractMethodBody(sys, "public static bool CastSkill(SoulState soul, Player player, LearnedSkill skill)");
            Assert.Contains("soul.Spirit -= castCost;", cast);
            Assert.Contains("soul.Spirit -= holdCost;", cast);
            Assert.DoesNotContain("SpiritDrainRuntime", cast);
            Assert.DoesNotContain("SpiritDrainRuntime.Note(", cast);
            Assert.DoesNotContain("NoteOngoingSpiritDrain", cast);

            // 其它一次性/武器扣魂文件不落账
            Assert.Equal(0, CountOf(SourceLockKit.StripComments(ReadSource("src", "AirJumpRuntime.cs")), "SpiritDrainRuntime"));
            Assert.Equal(0, CountOf(SourceLockKit.StripComments(ReadSource("src", "SoulFoodRuntime.cs")), "SpiritDrainRuntime"));
            // 领域 hp/体力分支不得落账：Note 在全文件只 1 处且已在 ChargeDrainTick 魂力分支内（上一条锁逐字钉住）
            Assert.Equal(1, CountOf(SourceLockKit.StripComments(ReadSource("src", "SkillPrimitiveComponents.cs")), "SpiritDrainRuntime.Note("));
        }

        // ---------- 工具 ----------

        private static string ExtractClassUpdate(string code, string classAnchor)
        {
            int idx = code.IndexOf(classAnchor, StringComparison.Ordinal);
            Assert.True(idx > 0, "找不到类锚：" + classAnchor);
            return SourceLockKit.ExtractMethodBody(code, "void Update()", idx);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, idx = 0;
            while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
            {
                count++;
                idx += needle.Length;
            }
            return count;
        }

        private static IEnumerable<string> EnumerateSourceFiles(string srcRoot)
        {
            foreach (string file in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                string norm = file.Replace('\\', '/');
                if (norm.Contains("/bin/") || norm.Contains("/obj/")) continue;
                yield return file;
            }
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
