using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 器武魂「留包即可」波 · E 片：弓/弩按原版逻辑（规格 cast-gate-spec-draft.md §2.3）
    //
    // 留包后「手持原生弓弩」是常态，而三个弓弩补丁原先只有一处有魂绑门：
    //   ① `PatchSoulAttackGate.Prefix`（Humanoid.StartAttack）—— W07 直接写 `w.m_shared.m_ammoType`，
    //      W08 写 `s_crossbowNext` + 核销 `AttackIntervalPct` + `return false`。**`m_shared` 是 prefab
    //      共享实例** ⇒ 对原生弓写 ammoType 会污染同类所有原版武器；W08 的 `return false` 还会让原生弩
    //      在间隔窗内连近战都打不出。
    //   ② `PatchBowSpirit.Prefix`（Attack.ProjectileAttackTriggered）—— 把 `m_attackProjectile` 换成
    //      武魂弹道并扣魂力；对原生弓生效 = 凭空改弹道。
    //   ③ `PatchBowDrawAmmo.Prefix`（Attack.StartDraw）—— **基线已有门**，本片只锁「不许被误删」。
    //
    // 为什么锁「相对位置」而不只锁「出现」（每条都对应一种真实坏法）：
    //   · 门挪到 W07 分支之后 ⇒ 原生弓的 `m_shared.m_ammoType` 已被写成 ""，污染共享 prefab
    //     （同类原版弓永久失去弹药键，且不随卸装恢复）；
    //   · 门挪到 W08 射速门之后 ⇒ 原生弩仍被写 `s_crossbowNext`、仍核销魂力次数条目，并可能 `return false`；
    //   · 门挪到 `GetCurrentWeapon()` 空判之前 ⇒ 空手时 `w.m_customData` 直接 NRE（被 catch 吞成假放行，
    //     而且日志每帧刷）；
    //   · 门写成正向 `if (有 dd_soulbound) { … }` 却漏 `return true` ⇒ 原生弓被当成武魂弓继续走完分支。
    //
    // 硬约束：零新增数据键 / JSON / cfg / ZDO / RPC（本片只加两行早退门）。
    // ============================================================================================
    public sealed class BowNativeWeaponGateTests
    {
        // ---------- 靶面锚点 ----------

        private const string BowSpiritClass = "public static class PatchBowSpirit";
        private const string BowDrawAmmoClass = "public static class PatchBowDrawAmmo";
        private const string SoulAttackGateClass = "public static class PatchSoulAttackGate";

        private const string BowSpiritSig = "static bool Prefix(Attack __instance)";
        private const string BowDrawAmmoSig = "static bool Prefix(Humanoid character, ItemDrop.ItemData weapon)";
        private const string SoulAttackGateSig =
            "static bool Prefix(Humanoid __instance, Character target, bool secondaryAttack)";

        // 三门各自的完整语句（形状锁：必须是「负向判 + return true」的早退门）
        private const string BowSpiritGate =
            "if (weapon.m_customData == null || !weapon.m_customData.ContainsKey(\"dd_soulbound\")) return true;";
        private const string SoulAttackGateGate =
            "if (w.m_customData == null || !w.m_customData.ContainsKey(\"dd_soulbound\")) return true;";
        private const string AnyGateNeedle = "ContainsKey(\"dd_soulbound\")";

        // ============================================================================================
        // 一、PatchSoulAttackGate.Prefix：统一魂绑门必须早于 W07 弹药分支与 W08 射速门
        // ============================================================================================

        [Fact]
        public void SoulAttackGate_GatePrecedesW07AmmoBranch()
        {
            string body = SoulAttackGateCode();
            int gate = GateIndex(body, SoulAttackGateGate, "PatchSoulAttackGate.Prefix");
            int w07 = body.IndexOf("soul.SoulId == \"W07\"", StringComparison.Ordinal);
            Assert.True(w07 > 0, "PatchSoulAttackGate.Prefix 里找不到 W07 分支判据（分支被改名/删掉？）");
            Assert.True(w07 > gate,
                "dd_soulbound 门必须早于 W07 分支：门若在其后，原生弓的 m_shared.m_ammoType 已被写空"
                + "（共享 prefab 污染，同类原版弓永久失去弹药键）。gate=" + gate + " W07=" + w07);

            // W08 同受同一道门保护
            int w08 = body.IndexOf("soul.SoulId == \"W08\"", StringComparison.Ordinal);
            Assert.True(w08 > gate, "dd_soulbound 门必须早于 W08 分支：gate=" + gate + " W08=" + w08);
        }

        [Fact]
        public void SoulAttackGate_GatePrecedesCrossbowFireRateGate()
        {
            string body = SoulAttackGateCode();
            int gate = GateIndex(body, SoulAttackGateGate, "PatchSoulAttackGate.Prefix");
            int nextRead = body.IndexOf("Time.time < s_crossbowNext", StringComparison.Ordinal);
            int nextWrite = body.IndexOf("s_crossbowNext = Time.time + interval", StringComparison.Ordinal);
            int consume = body.IndexOf("SkillChargeRules.TryConsumeFor", StringComparison.Ordinal);

            Assert.True(nextRead > 0 && nextWrite > 0, "PatchSoulAttackGate.Prefix 里找不到 s_crossbowNext 读写（射速门被挪走？）");
            Assert.True(consume > 0, "PatchSoulAttackGate.Prefix 里找不到 AttackIntervalPct 核销点");
            Assert.True(nextRead > gate,
                "s_crossbowNext 读门必须晚于 dd_soulbound 门：门若挪到射速门下面，原生弩仍被写 next"
                + "且在间隔窗内 return false（连近战都打不出）。gate=" + gate + " nextRead=" + nextRead);
            Assert.True(nextWrite > gate,
                "s_crossbowNext 赋值必须晚于 dd_soulbound 门：gate=" + gate + " nextWrite=" + nextWrite);
            Assert.True(consume > gate,
                "魂力次数核销必须晚于 dd_soulbound 门：门若在其后，手持原生弩开火会白白核销武魂条目。"
                + "gate=" + gate + " consume=" + consume);
        }

        [Fact]
        public void SoulAttackGate_GateAfterWeaponNullCheckAndW22Branch()
        {
            string body = SoulAttackGateCode();
            int gate = GateIndex(body, SoulAttackGateGate, "PatchSoulAttackGate.Prefix");

            // 门里有 w.m_customData 解引用 ⇒ 必须晚于空手/无 shared 早退（否则空手 NRE）
            int nullCheck = body.IndexOf("if (w == null || w.m_shared == null) return true;", StringComparison.Ordinal);
            Assert.True(nullCheck > 0, "PatchSoulAttackGate.Prefix 的 GetCurrentWeapon 空判被改写了（门会 NRE）");
            Assert.True(gate > nullCheck, "dd_soulbound 门不得早于武器空判：gate=" + gate + " nullCheck=" + nullCheck);

            // W22 灵肴鼎分支自带 IsHoldingW22Soulbound 判据，本片不改变其行为 ⇒ 门必须落在它之后
            int w22 = body.IndexOf("soul.SoulId == \"W22\"", StringComparison.Ordinal);
            Assert.True(w22 > 0, "PatchSoulAttackGate.Prefix 里找不到 W22 分支");
            Assert.True(gate > w22, "dd_soulbound 门不得插进 W22 分支之前（会改变 W22 既有行为）：gate="
                + gate + " W22=" + w22);
        }

        // ============================================================================================
        // 二、PatchBowSpirit.Prefix：门必须早于「按 ammoType 决定是否走魂力」与弹道替换
        // ============================================================================================

        [Fact]
        public void BowSpirit_GatePrecedesAmmoDecisionAndProjectileOverride()
        {
            string body = BowSpiritCode();
            int gate = GateIndex(body, BowSpiritGate, "PatchBowSpirit.Prefix");

            // 门必须晚于空判与「只认 Bow 类物品」判据（原生近战/法杖不走本补丁）
            int nullCheck = body.IndexOf("if (weapon == null || weapon.m_shared == null) return true;", StringComparison.Ordinal);
            Assert.True(nullCheck > 0 && gate > nullCheck, "dd_soulbound 门不得早于武器空判：gate=" + gate);
            int itemTypeCheck = body.IndexOf("ItemDrop.ItemData.ItemType.Bow", StringComparison.Ordinal);
            Assert.True(itemTypeCheck > 0 && gate > itemTypeCheck,
                "dd_soulbound 门不得早于 ItemType.Bow 判据：gate=" + gate + " itemType=" + itemTypeCheck);

            // 方法体顶部有一段纯诊断日志 `if (s_enterCount < 10) { … }`，里面确实读了一次 m_ammoType（只用于打印）。
            // 它不参与行为判定，不能当靶面；行为面的第一次 m_ammoType 读必须在门之后。
            string logBlock = SourceLockKit.ExtractBracedBlockAfter(body, "if (s_enterCount < 10)", "诊断日志块");
            int logStart = body.IndexOf(logBlock, StringComparison.Ordinal);
            Assert.True(logStart > 0, "PatchBowSpirit.Prefix 的诊断日志块定位失败（结构被改？）");
            int logEnd = logStart + logBlock.Length;
            Assert.True(gate > logEnd, "dd_soulbound 门落进了诊断日志块或落在其前：gate=" + gate + " logEnd=" + logEnd);

            int ammoRead = body.IndexOf("!string.IsNullOrEmpty(weapon.m_shared.m_ammoType)", logEnd, StringComparison.Ordinal);
            Assert.True(ammoRead > 0, "PatchBowSpirit.Prefix 里找不到「有真实箭矢就早退」的 ammoType 读取（判定被改写？）");
            Assert.True(ammoRead > gate,
                "dd_soulbound 门必须早于 ammoType 行为判定：门若在其后，原生弓（ammoType 非空）虽然也会早退，"
                + "但路径依赖上游补丁不许污染原生弓这一脆弱前提。gate=" + gate + " ammoRead=" + ammoRead);

            int projOverride = body.IndexOf("__instance.m_attackProjectile = prefab", StringComparison.Ordinal);
            Assert.True(projOverride > 0, "PatchBowSpirit.Prefix 里找不到弹道替换点");
            Assert.True(projOverride > gate,
                "dd_soulbound 门必须早于弹道替换/扣魂力：gate=" + gate + " override=" + projOverride);

            int spiritCost = body.IndexOf("SkillSystem.SpendSpirit(", StringComparison.Ordinal);
            Assert.True(spiritCost > gate, "扣魂力必须晚于 dd_soulbound 门：gate=" + gate + " cost=" + spiritCost);
        }

        // ============================================================================================
        // 三、PatchBowDrawAmmo.Prefix：基线已有的门必须原样在位（本片不动，只防误删）
        // ============================================================================================

        [Fact]
        public void BowDrawAmmo_ExistingGateStillPresent()
        {
            // 与上面两个门同款写法，变量名是 weapon
            string body = BowDrawAmmoCode();
            int gate = GateIndex(body, BowSpiritGate, "PatchBowDrawAmmo.Prefix");
            Assert.Equal(1, CountOccurrences(body, AnyGateNeedle));

            int nullCheck = body.IndexOf("if (weapon == null || weapon.m_shared == null) return true;", StringComparison.Ordinal);
            Assert.True(nullCheck > 0 && gate > nullCheck, "PatchBowDrawAmmo.Prefix 的门不得早于武器空判：gate=" + gate);
            int itemTypeCheck = body.IndexOf("ItemDrop.ItemData.ItemType.Bow", StringComparison.Ordinal);
            Assert.True(itemTypeCheck > 0 && gate > itemTypeCheck,
                "PatchBowDrawAmmo.Prefix 的门不得早于 ItemType.Bow 判据：gate=" + gate);

            // 门之后的 ammoType 写点：这行写的是共享 prefab，门一旦失效就是同类原版弓全废
            int ammoWrite = body.IndexOf("weapon.m_shared.m_ammoType = \"\"", StringComparison.Ordinal);
            Assert.True(ammoWrite > gate, "W08 清空 ammoType 的写点必须在门之后：gate=" + gate + " write=" + ammoWrite);
        }

        // ============================================================================================
        // 四、合计门数 + 门不得被不可达包裹（`if (false) { … }` 式假门）
        // ============================================================================================

        [Fact]
        public void AllThreeBowPatches_HaveAtLeastThreeSoulboundGates()
        {
            int bowSpirit = CountOccurrences(BowSpiritCode(), AnyGateNeedle);
            int bowDrawAmmo = CountOccurrences(BowDrawAmmoCode(), AnyGateNeedle);
            int soulAttackGate = CountOccurrences(SoulAttackGateCode(), AnyGateNeedle);

            Assert.True(bowSpirit >= 1, "PatchBowSpirit.Prefix 缺 dd_soulbound 门");
            Assert.True(bowDrawAmmo >= 1, "PatchBowDrawAmmo.Prefix 缺 dd_soulbound 门（原有门被删？）");
            Assert.True(soulAttackGate >= 1, "PatchSoulAttackGate.Prefix 缺 dd_soulbound 门");
            Assert.True(bowSpirit + bowDrawAmmo + soulAttackGate >= 3,
                "三个弓弩补丁合计 dd_soulbound 门应 ≥ 3 处，实测 " + (bowSpirit + bowDrawAmmo + soulAttackGate));
        }

        [Fact]
        public void AllThreeGates_NotInsideConditionalWrapper()
        {
            // 源码锁的天花板是「恰好出现 + 先后正确」，对 `if (false) { 门 }` 这类不可达包裹无能为力。
            // 这里审每个门的祖先块头：只允许方法体与 try（不得是 if/else/while/for/switch/do）。
            AssertGateNotWrapped(BowSpiritCode(), BowSpiritGate, "PatchBowSpirit.Prefix");
            AssertGateNotWrapped(BowDrawAmmoCode(), BowSpiritGate, "PatchBowDrawAmmo.Prefix");
            AssertGateNotWrapped(SoulAttackGateCode(), SoulAttackGateGate, "PatchSoulAttackGate.Prefix");
        }

        // ============================================================================================
        // 靶面与工具
        // ============================================================================================

        // 注释不进断言靶面（门自身那句注释里也带 "dd_soulbound" 字样，剥掉后计数才是「代码里的门」）
        private static string BowSpiritCode()
        {
            return SourceLockKit.StripComments(BowSpiritBody());
        }

        private static string BowDrawAmmoCode()
        {
            return SourceLockKit.StripComments(BowDrawAmmoBody());
        }

        private static string SoulAttackGateCode()
        {
            return SourceLockKit.StripComments(SoulAttackGateBody());
        }

        private static string BowSpiritBody()
        {
            return PrefixBody(BowSpiritClass, BowSpiritSig);
        }

        private static string BowDrawAmmoBody()
        {
            return PrefixBody(BowDrawAmmoClass, BowDrawAmmoSig);
        }

        private static string SoulAttackGateBody()
        {
            return PrefixBody(SoulAttackGateClass, SoulAttackGateSig);
        }

        /// <summary>先切类块再切方法体：同文件里还有别的 `Prefix`，只按签名切会切错目标。</summary>
        private static string PrefixBody(string className, string signature)
        {
            string source = ReadSource("src", "SkillSystem.cs");
            string classBlock = SourceLockKit.ExtractBracedBlockAfter(source, className, "类块 " + className);
            return SourceLockKit.ExtractMethodBody(classBlock, signature);
        }

        /// <summary>门的位置下标（找不到就红：门被删/被改写形状）。</summary>
        private static int GateIndex(string body, string gateStatement, string label)
        {
            int gate = body.IndexOf(gateStatement, StringComparison.Ordinal);
            Assert.True(gate > 0,
                label + " 缺少魂绑门（原生弓弩会被当成武魂弓）：期望原句 `" + gateStatement + "`");
            return gate;
        }

        private static void AssertGateNotWrapped(string body, string gateStatement, string label)
        {
            int gate = GateIndex(body, gateStatement, label);
            int needle = body.IndexOf("ContainsKey(", gate, StringComparison.Ordinal);
            Assert.True(needle > gate, label + " 门语句里找不到 ContainsKey 调用");

            int[] openers = SourceLockKit.EnclosingBlockOpeners(body, needle);
            Assert.True(openers.Length >= 1, label + " 门的祖先块扫描为空（下标不在代码位置？）");
            for (int i = 0; i < openers.Length; i++)
            {
                string header = SourceLockKit.BlockHeaderBefore(body, openers[i]);
                Assert.False(IsConditionalHeader(header),
                    label + " 的 dd_soulbound 门被包在条件/循环块里（块头 `" + header + "`）——条件恒假时门形同不存在");
            }
        }

        private static bool IsConditionalHeader(string header)
        {
            if (string.IsNullOrEmpty(header)) return false;   // 方法体本身
            string h = header.TrimStart();
            return h.StartsWith("if", StringComparison.Ordinal)
                || h.StartsWith("else", StringComparison.Ordinal)
                || h.StartsWith("while", StringComparison.Ordinal)
                || h.StartsWith("for", StringComparison.Ordinal)
                || h.StartsWith("switch", StringComparison.Ordinal)
                || h.StartsWith("do", StringComparison.Ordinal);
        }

        private static int CountOccurrences(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
            int count = 0;
            int at = 0;
            while (true)
            {
                at = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                at += needle.Length;
            }
        }

        private static string ReadSource(params string[] relativeParts)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(relativeParts)), Encoding.UTF8);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
