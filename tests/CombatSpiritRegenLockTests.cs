using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 方向 A「脱战快回 / 战斗慢回」（尘拍板 2026-12-26，2026-12-27 修正为「只折基础」）：
    /// 自动回魂战斗中只把基础段 ×0.5、脱战 ×1.0（不变）；定值段（StatusStat.SpiritRegen 的 flat，被动/光环给的 X/s）
    /// 在战斗中照旧 100% 给。
    /// 「不直接」口径：不加 UI 提示 / 不改面板显示 / 不加 cfg 键（Core 常量单源）。
    /// 本锁钉住四件：
    ///   ① 宿主唯一自动回魂点（DouluoDalu.cs Update）调 Core 的 AutoRegenPerSecondWithDrainGate（持续扣魂停回门
    ///      + 只折基础），喂两段属性（SpiritRegenBasePerSecond / SpiritRegenFlatPerSecond）、不读总值属性
    ///      soul.SpiritRegenPerSecond（总值含 flat，拿它再乘率会把 flat 也折半 ⇒ 违反「只折基础」）；
    ///      战况输入来自既有脱战判定单源 PassiveRuntime.IsOutOfCombat（禁另写第二份判定、禁混用 IsTargeted 等第二口径）；
    ///      回魂点每帧问战况不直调 IsOutOfCombat，而是走限频读口 PassiveRuntime.IsOutOfCombatCached（尘 2026-12-27 追加单：
    ///      缓存键含 LastCombatAt、TTL 0.2s、复用被动 tick 0.15s 的结果；判定口径仍是同一个 IsOutOfCombat，另有独立锁钉死）；
    ///      持续扣魂输入来自 Core 单源 SpiritDrainRuntime.IsDraining（尘拍板 2026-12-27 新规则，另见 SpiritDrainNoRegenLockTests）；
    ///   ② SpiritRegenPerSecond getter 仍是 Max(0, 基础段 + 定值段)、不含乘率/战况（面板/探针/属性显示仍是原值），
    ///      且三个属性各自职责分明（基础段只含 等级/环/武魂倍率/百分比通道；定值段只读 StatusStat.SpiritRegen）；
    ///   ③ Core 单源 CombatAutoRegenPerSecond 的表达式是「basePerSecond * AutoRegenMultiplier(inCombat) + flatPerSecond」
    ///      （flat 不乘乘率）并保 Math.Max(0f, …) 下限（脱战 == getter 值）；
    ///   ④ 全 src 没有第二份乘率副本 / 魔法数字 0.5 副本，Core 常量不读 cfg（不进配置）。
    /// 说明（预留口子）：若将来尘拍板改力度（如 0.6）或暴露 cfg 键 / 面板显示，须按新口径同步本锁
    /// （改 SpiritRules 常量 + 本锁对应断言），不是为过关放宽。
    /// </summary>
    public sealed class CombatSpiritRegenLockTests
    {
        [Fact]
        public void AutoRegenSite_UsesTwoSegmentCoreCall_WithExistingOutOfCombatSource()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));

            // 战况输入 = 现有脱战判定单源取反（战斗 = 非脱战）；回魂点每帧走限频读口（缓存版），不直调无缓存的 IsOutOfCombat
            Assert.Contains("bool inCombat = !PassiveRuntime.IsOutOfCombatCached(player, soul);", code);
            Assert.Equal(0, CountOf(code, "PassiveRuntime.IsOutOfCombat("));
            Assert.Equal(1, CountOf(code, "IsOutOfCombatCached("));
            // 持续扣魂输入 = Core 单源账本（宿主只查，不自己落账/清账）
            Assert.Contains("bool sustainedDrainActive = SpiritDrainRuntime.IsDraining(player.GetInstanceID(), Time.time);", code);
            Assert.Equal(1, CountOf(code, "SpiritDrainRuntime.IsDraining("));
            Assert.Equal(0, CountOf(code, "SpiritDrainRuntime.Note("));
            Assert.Equal(0, CountOf(code, "SpiritDrainRuntime.Clear("));
            // 唯一自动回魂点调 Core 的门面函数（持续扣魂停回门 + 只折基础），入参是两段属性（不是总值属性）
            Assert.Contains(
                "soul.Spirit = Mathf.Min(soul.SpiritMax, soul.Spirit + SpiritRules.AutoRegenPerSecondWithDrainGate(soul.SpiritRegenBasePerSecond, soul.SpiritRegenFlatPerSecond, inCombat, sustainedDrainActive) * Time.deltaTime);",
                code);
            Assert.Equal(1, CountOf(code, "SpiritRules.AutoRegenPerSecondWithDrainGate("));
            // 宿主不得自己调底层函数（门与折基础都只在 Core 生效）
            Assert.Equal(0, CountOf(code, "SpiritRules.CombatAutoRegenPerSecond("));
            Assert.Equal(1, CountOf(code, "soul.SpiritRegenBasePerSecond"));
            Assert.Equal(1, CountOf(code, "soul.SpiritRegenFlatPerSecond"));
            // 宿主不得读总值属性回魂（含 flat，再乘率会把 flat 折半）
            Assert.Equal(0, CountOf(code, "soul.SpiritRegenPerSecond"));
            // 宿主不得自己乘乘率（乘率只经 Core 函数生效）
            Assert.Equal(0, CountOf(code, "SpiritRules.AutoRegenMultiplier("));
            // 总值属性不得被任何乘法消费（面板/探针只读）
            Assert.Equal(0, CountOf(code, "SpiritRegenPerSecond *"));
            // 两段属性不得在宿主被就地乘率（含魔法数字 0.5 副本）
            Assert.Equal(0, CountOf(code, "SpiritRegenBasePerSecond *"));
            Assert.Equal(0, CountOf(code, "SpiritRegenFlatPerSecond *"));
            Assert.Equal(0, CountOf(code, "IsTargeted("));                     // 禁混用第二口径
            Assert.DoesNotContain("SpiritRegenPerSecond * 0.5", code);
            Assert.DoesNotContain("SpiritRegenBasePerSecond * 0.5", code);
            Assert.DoesNotContain("0.5f * soul.SpiritRegen", code);
        }

        [Fact]
        public void SpiritRegenGetters_SplitTwoSegments_StayUnscaled_AndWithoutCombatState()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));
            string getter = SourceLockKit.ExtractMethodBody(code, "public float SpiritRegenPerSecond");
            string baseGetter = SourceLockKit.ExtractMethodBody(code, "public float SpiritRegenBasePerSecond");
            string flatGetter = SourceLockKit.ExtractMethodBody(code, "public float SpiritRegenFlatPerSecond");

            foreach (string body in new[] { getter, baseGetter, flatGetter })
            {
                // 面板 / 探针 / 属性显示读的是这些属性 ⇒ 必须保持原值，不带任何战况乘率
                Assert.DoesNotContain("AutoRegenMultiplier", body);
                Assert.DoesNotContain("CombatAutoRegenPerSecond", body);
                Assert.DoesNotContain("AutoRegenPerSecondWithDrainGate", body);
                Assert.DoesNotContain("SpiritDrainRuntime", body);
                Assert.DoesNotContain("IsDraining", body);
                Assert.DoesNotContain("sustainedDrainActive", body);
                Assert.DoesNotContain("IsOutOfCombat", body);
                Assert.DoesNotContain("PassiveRuntime", body);
                Assert.DoesNotContain("InCombat", body);
                Assert.DoesNotContain("0.5", body);
            }

            // 总值 = Max(0, 基础段 + 定值段)（与原 getter 逐位等价），本身不含乘法
            Assert.Contains("Mathf.Max(0f, SpiritRegenBasePerSecond + SpiritRegenFlatPerSecond)", getter);
            Assert.DoesNotContain("*", getter);

            // 基础段 = 等级/环/武魂倍率/百分比通道（不含 flat 定值项）
            Assert.Contains("SpiritRules.ApplySoulRegenBonus(", baseGetter);
            Assert.Contains("CombatPipeline.ComputeSpiritRegenMultiplier(1f, DdBuffs.Get(this, StatusStat.SpiritRegenPct))", baseGetter);
            Assert.DoesNotContain("DdBuffs.Get(this, StatusStat.SpiritRegen)", baseGetter);

            // 定值段 = 只读 StatusStat.SpiritRegen（不含百分比通道 / 基础倍率）
            Assert.Contains("DdBuffs.Get(this, StatusStat.SpiritRegen)", flatGetter);
            Assert.DoesNotContain("SpiritRegenPct", flatGetter);
            Assert.DoesNotContain("ApplySoulRegenBonus", flatGetter);
        }

        [Fact]
        public void AutoRegenMultiplier_AndTwoSegmentHelper_HaveNoSecondCopyInSrc()
        {
            var unexpectedMultiplier = new List<string>();
            var unexpectedHelper = new List<string>();
            var unexpectedGate = new List<string>();
            var unexpectedAllowed = new List<string>();
            int coreMultiplier = 0, coreHelper = 0, hostMultiplier = 0, hostHelper = 0;
            int coreGate = 0, hostGate = 0, coreAllowed = 0, hostAllowed = 0;
            foreach (string file in EnumerateSourceFiles(Path.Combine(RepoRoot(), "src")))
            {
                string code = SourceLockKit.StripComments(File.ReadAllText(file));
                string name = Path.GetFileName(file);
                bool isCore = string.Equals(name, "SpiritRules.cs", StringComparison.Ordinal);
                bool isHost = string.Equals(name, "DouluoDalu.cs", StringComparison.Ordinal);

                int nMult = CountOf(code, "AutoRegenMultiplier");
                if (nMult > 0)
                {
                    if (isCore) coreMultiplier += nMult;
                    else if (isHost) hostMultiplier += nMult;
                    else unexpectedMultiplier.Add(name + "×" + nMult);
                }

                int nHelper = CountOf(code, "CombatAutoRegenPerSecond");
                if (nHelper > 0)
                {
                    if (isCore) coreHelper += nHelper;
                    else if (isHost) hostHelper += nHelper;
                    else unexpectedHelper.Add(name + "×" + nHelper);
                }

                int nGate = CountOf(code, "AutoRegenPerSecondWithDrainGate");
                if (nGate > 0)
                {
                    if (isCore) coreGate += nGate;
                    else if (isHost) hostGate += nGate;
                    else unexpectedGate.Add(name + "×" + nGate);
                }

                int nAllowed = CountOf(code, "AutoRegenAllowedWhileDraining");
                if (nAllowed > 0)
                {
                    if (isCore) coreAllowed += nAllowed;
                    else if (isHost) hostAllowed += nAllowed;
                    else unexpectedAllowed.Add(name + "×" + nAllowed);
                }
            }

            Assert.Empty(unexpectedMultiplier);
            Assert.Empty(unexpectedHelper);
            Assert.Empty(unexpectedGate);
            Assert.Empty(unexpectedAllowed);
            Assert.Equal(0, hostMultiplier);             // 宿主不再直接碰乘率（只经 Core 函数）
            Assert.Equal(0, hostHelper);                 // 宿主只经门面函数（CombatAutoRegenPerSecond 只在 Core 内含）
            Assert.Equal(1, hostGate);                   // 宿主唯一回魂点
            Assert.Equal(0, hostAllowed);                // 停回判定只在 Core 门面里生效
            // Core：乘率定义 1 次 + 只折基础函数内引用 1 次；
            // CombatAutoRegenPerSecond 定义 1 次 + 停回门面内引用 1 次；
            // 停回纯规则定义 1 次 + 门面内引用 1 次；门面函数定义 1 次（宿主调用 1 次）
            Assert.Equal(2, coreMultiplier);
            Assert.Equal(2, coreHelper);
            Assert.Equal(2, coreAllowed);
            Assert.Equal(1, coreGate);

            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "SpiritRules.cs"));
            Assert.Equal(1, CountOf(core, "public static float AutoRegenMultiplier(bool inCombat)"));
            Assert.Equal(1, CountOf(core, "public static float CombatAutoRegenPerSecond(float basePerSecond, float flatPerSecond, bool inCombat)"));
            Assert.Equal(1, CountOf(core, "public static bool AutoRegenAllowedWhileDraining(bool sustainedDrainActive)"));
            Assert.Equal(1, CountOf(core, "public static float AutoRegenPerSecondWithDrainGate(float basePerSecond, float flatPerSecond, bool inCombat, bool sustainedDrainActive)"));
            // 只折基础：flat 不乘乘率，且保留与 getter 一致的下限钳制（脱战 == getter 原值）
            Assert.Contains("Math.Max(0f, basePerSecond * AutoRegenMultiplier(inCombat) + flatPerSecond)", core);
            Assert.DoesNotContain("flatPerSecond *", core);
            Assert.DoesNotContain("Multiplier(inCombat) * flatPerSecond", core);
            // 停回门：持续扣魂中直接返 0（完全停，不是打折），否则原样走只折基础函数
            Assert.Contains("if (!AutoRegenAllowedWhileDraining(sustainedDrainActive)) return 0f;", core);
            Assert.Contains("return CombatAutoRegenPerSecond(basePerSecond, flatPerSecond, inCombat);", core);
        }

        [Fact]
        public void OutOfCombatRead_AtRegenSite_IsThrottled_AndSingleSourced()
        {
            string host = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));
            // 回魂点（宿主）不得自己扫敌对 AI，也不得直调无缓存的 IsOutOfCombat
            Assert.DoesNotContain("HasAlertedHostileNear", host);
            Assert.DoesNotContain("BaseAI", host);
            Assert.DoesNotContain("IsAlerted", host);
            Assert.Equal(0, CountOf(host, "PassiveRuntime.IsOutOfCombat("));

            string passive = SourceLockKit.StripComments(ReadSource("src", "PassiveRuntime.cs"));
            // 判定单源：IsOutOfCombat 定义恰 1；HasAlertedHostileNear 只有 1 份定义 + IsOutOfCombat 里 1 处调用
            Assert.Equal(1, CountOf(passive, "public static bool IsOutOfCombat(Player player, SoulState soul)"));
            Assert.Equal(2, CountOf(passive, "HasAlertedHostileNear("));
            string isOocBody = SourceLockKit.ExtractMethodBody(passive, "public static bool IsOutOfCombat(Player player, SoulState soul)");
            Assert.Contains("HasAlertedHostileNear(player, HostileAlertRadius)", isOocBody);
            Assert.Contains("PassiveOutOfCombatRules.IsOutOfCombat(", isOocBody);

            // 限频读口：缓存版定义恰 1，内部只调同一个 IsOutOfCombat，自己不算脱战
            Assert.Equal(1, CountOf(passive, "public static bool IsOutOfCombatCached(Player player, SoulState soul)"));
            string cachedBody = SourceLockKit.ExtractMethodBody(passive, "public static bool IsOutOfCombatCached(Player player, SoulState soul)");
            Assert.Equal(2, CountOf(cachedBody, "IsOutOfCombat(player, soul)"));   // 拿不到缓存回退 1 + 未命中重算 1
            Assert.DoesNotContain("HasAlertedHostileNear", cachedBody);
            Assert.DoesNotContain("PassiveOutOfCombatRules", cachedBody);
            Assert.DoesNotContain("IsAlerted", cachedBody);
            Assert.DoesNotContain("BaseAI", cachedBody);
            // 缓存键含参战时间（LastCombatAt 变即失效重算）+ 走 Core 缓存槽的 TryGet/Store
            Assert.Contains("st.LastCombatAt", cachedBody);
            Assert.Contains("st.OocCache.TryGet(", cachedBody);
            Assert.Contains("st.OocCache.Store(", cachedBody);
            Assert.Contains("player.GetInstanceID()", cachedBody);
            Assert.Contains("soul.SoulId", cachedBody);

            // 被动脱战 tick：判定仍是直调 IsOutOfCombat（语义不变），只是顺手写缓存给回魂点复用
            string tickBody = SourceLockKit.ExtractMethodBody(passive, "private static void TickOutOfCombat(");
            Assert.Contains("bool isOoc = IsOutOfCombat(player, soul);", tickBody);
            Assert.Contains("oocCache.Store(now,", tickBody);
            Assert.DoesNotContain("HasAlertedHostileNear", tickBody);
            Assert.Contains("public readonly OutOfCombatCache OocCache = new OutOfCombatCache();", passive);
            // 生命周期清空：重生复位 + 退世界各 1 处
            Assert.Equal(2, CountOf(passive, "st.OocCache.Invalidate();"));

            // 缓存本体在 Core（纯缓存，不含任何第二份脱战判定 / 不碰 Unity）
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "OutOfCombatCache.cs"));
            Assert.Contains("public const float DefaultTtlSeconds = 0.2f;", core);
            Assert.DoesNotContain("BaseAI", core);
            Assert.DoesNotContain("IsAlerted", core);
            Assert.DoesNotContain("PassiveOutOfCombatRules", core);
            Assert.DoesNotContain("UnityEngine", core);
            Assert.DoesNotContain("Time.time", core);
            Assert.DoesNotContain("IsOutOfCombat(", core);
        }

        [Fact]
        public void CombatRegenFactor_IsCoreConstantOnly_NotCfg()
        {
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "SpiritRules.cs"));

            Assert.Contains("public const float InCombatAutoRegenFactor = 0.5f;", core);
            Assert.Contains("public const float OutOfCombatAutoRegenFactor = 1f;", core);
            // 不进 cfg：Core 规则层不读任何配置对象
            Assert.DoesNotContain("Cfg", core);

            // 宿主也不得为这套乘率新增 cfg 键（全 DouluoDalu.cs 无该语义的 Bind* 绑定）
            string dll = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));
            Assert.DoesNotContain("战斗回魂", dll);
            Assert.DoesNotContain("InCombatAutoRegenFactor", dll);
            Assert.DoesNotContain("OutOfCombatAutoRegenFactor", dll);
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
