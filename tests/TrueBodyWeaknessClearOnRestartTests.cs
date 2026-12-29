using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 兽武魂真身重做波 · **A2 重进清虚弱账本锁**（口径卡 §53 尘拍 A2；§50.2 缺陷 A；§52.2 ②b 分析；裁决 adjudication-b11-rerun ②b）。
    ///
    /// <para>
    /// 缺陷 A 的产品面处置（口径卡 §53）：重进真身时，机制侧（<c>s_weaknessUntil/s_activeMechanic</c>）本就由
    /// <c>TrueBodyWeakness.BeginSnapshot</c> 清掉，但 <c>soul.Ledger</c> 里的 <c>form:weak:*</c> 虚弱条目会一直挂到
    /// 各自 Duration 自然到期（坦克攻速 −35% ⇒ 克隆速度镜像 ×0.65 ⇒ B23 吐息 8.571÷0.65=13.19 判废）——「半清」。
    /// </para>
    /// <para>
    /// A2 处方（不改 <c>BeginSnapshot</c> 签名，避开 A1 破锁）：在 <c>SkillSystem.TrueBody</c> 的
    /// <c>TrueBodyWeakness.BeginSnapshot(soul.SoulId, durationSeconds);</c> 调用点**之前**加一行
    /// <c>soul.Ledger.RemoveBySourcePrefix(TrueBodyWeaknessRules.SourcePrefix);</c>（与 <c>TrueBodyWeakness.OnEnded</c>
    /// <c>:615</c> 写账本同前缀单源）。⇒ <c>TrueBodyT4DurationRulesTests.cs:125/126</c> 两锁不破。
    /// </para>
    /// <para>
    /// 锁面：① 离线真值表（重进清 <c>form:weak:</c> 账本／无记录无副作用／只清该前缀不误清其它账本）；
    /// ② 宿主源码锁（清账句确在 <c>TrueBody</c> 体内且排在 <c>BeginSnapshot</c> 之前、全文件恰一处、
    /// <c>BeginSnapshot</c> 签名逐字未改、EndTrueBody 收尾口径未动）；
    /// ③ 变异反例（去清账句 ⇒ 红／误清别的账本前缀 ⇒ 红／把清账挪到 BeginSnapshot 之后 ⇒ 红／
    /// 改 BeginSnapshot 签名 ⇒ T4 两锁红——证 A2 不破锁）。
    /// </para>
    /// </summary>
    public sealed class TrueBodyWeaknessClearOnRestartTests
    {
        // 真身收尾写账本时刻 / canon 300s 真身的虚弱窗（10+300×3% = 19s）；断言时刻取窗内
        private const float EndNow = 100f;
        private const float CheckNow = 101f;
        private const float TrueBodySeconds = 300f;

        // 三类「不属 form:weak:」的共存账本（重进清虚弱绝不能误清；统计量互不撞车便于逐 Stat 断言）
        private const string TrueBodyDmgKey = "form:truebody:dmg";
        private const string BeastMoveKey = "form:beast:move";
        private const string PassiveKey = "passive:perm:armor";
        private const float OtherDamagePct = 60f;
        private const float OtherBeastMovePct = 10f;
        private const float OtherPassiveArmorPct = 5f;

        private const string SkillSystemRel = "src/SkillSystem.cs";
        private const string TrueBodyInputRel = "src/TrueBodyInput.cs";
        private const string TrueBodyMethodSignature = "public static bool TrueBody(SoulState soul, Player player)";
        private const string EndTrueBodyMethodSignature = "public static void EndTrueBody(SoulState soul, Player player)";

        // A2 处方逐字（口径卡 §53）
        private const string ClearWeakLine = "soul.Ledger.RemoveBySourcePrefix(TrueBodyWeaknessRules.SourcePrefix);";
        private const string BeginSnapshotCall = "TrueBodyWeakness.BeginSnapshot(soul.SoulId, durationSeconds);";
        // T4DurationRulesTests:125 钉的签名原文（A2 不改签名）
        private const string BeginSnapshotSignature = "public static void BeginSnapshot(string soulId, float durationSeconds)";

        // ============================================================================================
        // ① 离线真值表：重进清 form:weak: 账本（Core StatusLedger + TrueBodyWeaknessRules）
        // ============================================================================================

        [Fact]
        public void Reenter_TankWeakness_GoneAfterClear_AttackSpeedPenaltyDoesNotLeakIntoNewBody()
        {
            // 场景＝缺陷 A 主线：坦克身收尾写 form:weak:atkspd(-35)/form:weak:stamina(-50)，
            // 虚弱窗内重进真身 ⇒ 清账后新身不带旧身坦克虚弱（克隆速度镜像不再 ×0.65）。
            var ledger = SeedOtherEntries(new StatusLedger());
            Assert.Equal(2, ApplyWeakness(ledger, "坦克"));

            // 清账前：虚弱确在账（且与共存账本叠加）
            Assert.Equal(TrueBodyWeaknessRules.TankAttackSpeedPct, ledger.GetStat(StatusStat.AttackSpeedPct, CheckNow, StatusCaps.Default), 3);
            Assert.Equal(TrueBodyWeaknessRules.TankStaminaRegenPct, ledger.GetStat(StatusStat.StaminaRegen, CheckNow, StatusCaps.Default), 3);

            // 重进真身：调用点执行 removeBySourcePrefix(form:weak:)
            int removed = ledger.RemoveBySourcePrefix(TrueBodyWeaknessRules.SourcePrefix);
            Assert.Equal(2, removed);

            // 清账后：坦克虚弱两维归零（只剩共存账本），新身无残留
            Assert.Equal(0f, ledger.GetStat(StatusStat.AttackSpeedPct, CheckNow, StatusCaps.Default), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.StaminaRegen, CheckNow, StatusCaps.Default), 3);
        }

        [Fact]
        public void Reenter_AgileWeakness_GoneAfterClear_OtherLedgersStillApply()
        {
            var ledger = SeedOtherEntries(new StatusLedger());
            Assert.Equal(2, ApplyWeakness(ledger, "敏攻"));

            // 清账前：敏攻 −40 移速 / −30 护甲 与共存账本叠在一起
            Assert.Equal(TrueBodyWeaknessRules.AgileMoveSpeedPct + OtherBeastMovePct,
                ledger.GetStat(StatusStat.MoveSpeedPct, CheckNow, StatusCaps.Default), 3);
            Assert.Equal(TrueBodyWeaknessRules.AgileArmorPct + OtherPassiveArmorPct,
                ledger.GetStat(StatusStat.ArmorPct, CheckNow, StatusCaps.Default), 3);

            Assert.Equal(2, ledger.RemoveBySourcePrefix(TrueBodyWeaknessRules.SourcePrefix));

            // 清账后：虚弱两维消失，共存账本原样仍在（不是 Clear() 一把清空）
            Assert.Equal(OtherBeastMovePct, ledger.GetStat(StatusStat.MoveSpeedPct, CheckNow, StatusCaps.Default), 3);
            Assert.Equal(OtherPassiveArmorPct, ledger.GetStat(StatusStat.ArmorPct, CheckNow, StatusCaps.Default), 3);
            Assert.Equal(OtherDamagePct, ledger.GetStat(StatusStat.DamagePct, CheckNow, StatusCaps.Default), 3);
            Assert.Equal(3, ledger.GetHudEntries(CheckNow).Count);
        }

        [Theory]
        [InlineData("坦克", "", "")]
        [InlineData("敏攻", "", "")]
        [InlineData("飞行", "", "")]
        [InlineData("法伤", "", "")]
        [InlineData("特殊", "", "")]
        [InlineData("毒虫", "", "")]
        [InlineData("", "", ArchetypeRules.CategoryWeapon)] // 器/辅助通用轻度虚弱（切片 F）
        public void Reenter_ClearsEveryProfileWeaknessEntry_AndOnlyThose(string weaknessProfile, string profile, string category)
        {
            var ledger = SeedOtherEntries(new StatusLedger());
            int applied = ApplyWeakness(ledger, weaknessProfile, profile, category);

            // 清账前：每条虚弱账本都在（毒虫无属性条目 ⇒ 0 条，纯机制侧）
            foreach (var w in TrueBodyWeaknessRules.WeaknessFor(weaknessProfile, profile, category, TrueBodySeconds).Value.Stats)
            {
                Assert.Equal(w.Value, ledger.GetStatBySourcePrefix(w.Stat, TrueBodyWeaknessRules.SourcePrefix, CheckNow), 3);
            }

            int removed = ledger.RemoveBySourcePrefix(TrueBodyWeaknessRules.SourcePrefix);

            // 清掉的条数与本次写入的条目数严格相等（不多清别的账本、不漏清自己的）
            Assert.Equal(applied, removed);
            // 虚弱前缀下一条不剩
            foreach (var w in TrueBodyWeaknessRules.WeaknessFor(weaknessProfile, profile, category, TrueBodySeconds).Value.Stats)
            {
                Assert.Equal(0f, ledger.GetStatBySourcePrefix(w.Stat, TrueBodyWeaknessRules.SourcePrefix, CheckNow), 3);
            }
            // 共存账本 3 条原样健在
            Assert.Equal(OtherDamagePct, ledger.GetStat(StatusStat.DamagePct, CheckNow, StatusCaps.Default), 3);
            Assert.Equal(OtherBeastMovePct, ledger.GetStat(StatusStat.MoveSpeedPct, CheckNow, StatusCaps.Default), 3);
            Assert.Equal(OtherPassiveArmorPct, ledger.GetStat(StatusStat.ArmorPct, CheckNow, StatusCaps.Default), 3);
        }

        [Fact]
        public void Reenter_NoWeaknessRecords_ClearIsNoOp()
        {
            // 无 form:weak: 记录（例如毒虫纯机制、或从未收尾写虚弱）⇒ 重进清账零副作用
            var ledger = SeedOtherEntries(new StatusLedger());
            var before = ledger.GetHudEntries(CheckNow);
            Assert.Equal(0, ledger.RemoveBySourcePrefix(TrueBodyWeaknessRules.SourcePrefix));
            var after = ledger.GetHudEntries(CheckNow);

            Assert.Equal(before.Count, after.Count);
            Assert.Equal(3, after.Count);
            Assert.Equal(OtherDamagePct, ledger.GetStat(StatusStat.DamagePct, CheckNow, StatusCaps.Default), 3);
            Assert.Equal(OtherBeastMovePct, ledger.GetStat(StatusStat.MoveSpeedPct, CheckNow, StatusCaps.Default), 3);
            Assert.Equal(OtherPassiveArmorPct, ledger.GetStat(StatusStat.ArmorPct, CheckNow, StatusCaps.Default), 3);
        }

        [Fact]
        public void Reenter_ClearIsIdempotent_AndRepeatedReentryStaysClean()
        {
            var ledger = SeedOtherEntries(new StatusLedger());
            Assert.Equal(2, ApplyWeakness(ledger, "坦克"));
            Assert.Equal(2, ledger.RemoveBySourcePrefix(TrueBodyWeaknessRules.SourcePrefix));
            // 连点/重入再清一次：0 条，不报错不误伤
            Assert.Equal(0, ledger.RemoveBySourcePrefix(TrueBodyWeaknessRules.SourcePrefix));
            Assert.Equal(0f, ledger.GetStat(StatusStat.AttackSpeedPct, CheckNow, StatusCaps.Default), 3);
            Assert.Equal(OtherDamagePct, ledger.GetStat(StatusStat.DamagePct, CheckNow, StatusCaps.Default), 3);
            Assert.Equal(3, ledger.GetHudEntries(CheckNow).Count);
        }

        [Fact]
        public void Reenter_ClearPrefixIsOrdinal_SimilarButDifferentPrefixNotTouched()
        {
            // 前缀匹配是 Ordinal（大小写敏感、逐字符）⇒ 长得像但不是 form:weak: 的键绝不能被误清
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest { SourceKey = "form:weak:atkspd", Stat = StatusStat.AttackSpeedPct, Value = -35f, Duration = 20f }, EndNow);
            ledger.Apply(new StatusRequest { SourceKey = "FORM:WEAK:atkspd", Stat = StatusStat.AttackSpeedPct, Value = -1f, Duration = 20f }, EndNow);
            ledger.Apply(new StatusRequest { SourceKey = "form:weak", Stat = StatusStat.MoveSpeedPct, Value = -2f, Duration = 20f }, EndNow);
            ledger.Apply(new StatusRequest { SourceKey = "form:weakly:move", Stat = StatusStat.MoveSpeedPct, Value = -3f, Duration = 20f }, EndNow);

            Assert.Equal(1, ledger.RemoveBySourcePrefix(TrueBodyWeaknessRules.SourcePrefix));

            // 真正的小写 form:weak:* 被清；其余三条近似键原样保留
            Assert.Equal(-1f, ledger.GetStat(StatusStat.AttackSpeedPct, CheckNow, StatusCaps.Default), 3);
            Assert.Equal(-5f, ledger.GetStat(StatusStat.MoveSpeedPct, CheckNow, StatusCaps.Default), 3);
            Assert.Equal(3, ledger.GetHudEntries(CheckNow).Count);
        }

        [Fact]
        public void WeaknessStatSpec_AllSourceKeysCarryTheSingleClearPrefix()
        {
            // 清账前缀必须盖住全部虚弱条目（单源：SourcePrefix 与 SourceKey 同一常量拼接）
            foreach (var profile in new[] { "敏攻", "坦克", "飞行", "毒虫", "法伤", "特殊" })
            {
                var spec = TrueBodyWeaknessRules.WeaknessFor(profile, "", "", TrueBodySeconds).Value;
                foreach (var w in spec.Stats)
                {
                    Assert.True(w.SourceKey.StartsWith(TrueBodyWeaknessRules.SourcePrefix, StringComparison.Ordinal),
                        "虚弱条目源键必须挂 form:weak: 前缀：" + w.SourceKey);
                }
            }
            Assert.Equal("form:weak:", TrueBodyWeaknessRules.SourcePrefix);
        }

        // ============================================================================================
        // ② 宿主源码锁：A2 处方确在 SkillSystem.TrueBody 内、排在 BeginSnapshot 之前、签名未改
        // ============================================================================================

        [Fact]
        public void SourceLock_A2_TrueBodyClearsWeakLedgerBeforeBeginSnapshot()
        {
            string skillSystem = ReadCode(SkillSystemRel);
            string body = SourceLockKit.ExtractMethodBody(skillSystem, TrueBodyMethodSignature);

            // 清账句在 TrueBody 体内，且排在 BeginSnapshot 调用点之前（先进身清账、再拍虚弱快照）
            int clear = body.IndexOf(ClearWeakLine, StringComparison.Ordinal);
            int snapshot = body.IndexOf(BeginSnapshotCall, StringComparison.Ordinal);
            Assert.True(clear >= 0, "SkillSystem.TrueBody 内必须有一行 " + ClearWeakLine);
            Assert.True(snapshot >= 0, "SkillSystem.TrueBody 内必须保留 BeginSnapshot 调用原句");
            Assert.True(clear < snapshot, "顺序红线：清 form:weak: 账本必须排在 BeginSnapshot 调用点之前（A2 处方 §53）");

            // 全文件恰一处（防在别处散落第二份清账）
            Assert.Equal(1, CountOf(skillSystem, "RemoveBySourcePrefix(TrueBodyWeaknessRules.SourcePrefix)"));
            // 清的前缀必须是同源常量（禁硬编码字符串 "form:weak:"）
            Assert.DoesNotContain("RemoveBySourcePrefix(\"form:weak:\")", skillSystem);
            // 不得改用 Clear() 一把清空（会误清共存账本）
            Assert.DoesNotContain("soul.Ledger.Clear()", body);
        }

        [Fact]
        public void SourceLock_A2_BeginSnapshotSignatureUnchanged()
        {
            string input = ReadCode(TrueBodyInputRel);
            string skillSystem = ReadCode(SkillSystemRel);

            // A2 口径：不改 BeginSnapshot 签名（A1 会破 T4DurationRulesTests:125/126 两锁）
            Assert.Equal(1, CountOf(input, BeginSnapshotSignature));
            Assert.Equal(1, CountOf(input, "public static void BeginSnapshot("));
            Assert.DoesNotContain("BeginSnapshot(SoulState", input);
            // 调用点仍是两参原句、全文件恰一处
            Assert.Equal(1, CountOf(skillSystem, BeginSnapshotCall));
            // 既有两锁（TrueBodyT4DurationRulesTests.cs:125/126）逐字复算仍绿
            Assert.True(T4DurationTwoLocksHold(input, skillSystem));
        }

        [Fact]
        public void SourceLock_A2_EndTrueBodyOnEndedPathUntouched()
        {
            string skillSystem = ReadCode(SkillSystemRel);
            string end = SourceLockKit.ExtractMethodBody(skillSystem, EndTrueBodyMethodSignature);
            // 退身写虚弱的既有口径（T1Wiring:204/207/222-227/296 撞锁面）未动
            Assert.Contains("soul.Ledger.RemoveBySourcePrefix(BeastFormRules.TrueBodySourcePrefix);", end);
            Assert.Contains("TrueBodyWeakness.OnEnded(soul, player);", end);
        }

        // ============================================================================================
        // ③ 变异反例（真改文本再跑同一把锁 ⇒ 必红）
        // ============================================================================================

        [Fact]
        public void Mutation_RemoveClearLine_OldWeaknessLeaksIntoNewBody_IsCaught()
        {
            string code = ReadCode(SkillSystemRel);
            Assert.True(A2HostInvariant(code), "正本必须先是绿的");

            // 变异：去掉清账句（退回「半清」原貌 —— 旧身 form:weak: 残留在新身上）
            string mutated = code.Replace(ClearWeakLine, "");
            Assert.DoesNotContain(ClearWeakLine, mutated);                      // 自证变异真的发生
            Assert.False(A2HostInvariant(mutated), "去掉清账句后，A2 源码锁必须判红");
        }

        [Fact]
        public void Mutation_ClearWrongPrefix_WipesOtherLedger_IsCaught()
        {
            string code = ReadCode(SkillSystemRel);
            Assert.True(A2HostInvariant(code), "正本必须先是绿的");

            // 变异：清错前缀（拿附体前缀来清 —— 真身开身会把 form:beast: 附体加值一并清掉，误清其它账本）
            string mutated = code.Replace(
                "RemoveBySourcePrefix(TrueBodyWeaknessRules.SourcePrefix)",
                "RemoveBySourcePrefix(BeastFormRules.SourcePrefix)");
            Assert.DoesNotContain("RemoveBySourcePrefix(TrueBodyWeaknessRules.SourcePrefix)", mutated);
            Assert.False(A2HostInvariant(mutated), "清错前缀（误清其它账本）后，A2 源码锁必须判红");
        }

        [Fact]
        public void Mutation_MoveClearAfterBeginSnapshot_OrderIsCaught()
        {
            string code = ReadCode(SkillSystemRel);
            Assert.True(A2HostInvariant(code), "正本必须先是绿的");

            // 变异：把清账句挪到 BeginSnapshot 调用之后（顺序反了：快照先拍、清账后做）
            string mutated = code.Replace(ClearWeakLine + "\n", "").Replace(
                BeginSnapshotCall, BeginSnapshotCall + "\n                " + ClearWeakLine);
            Assert.Contains(ClearWeakLine, mutated);
            Assert.True(mutated.IndexOf(BeginSnapshotCall, StringComparison.Ordinal)
                        < mutated.IndexOf(ClearWeakLine, StringComparison.Ordinal));
            Assert.False(A2HostInvariant(mutated), "清账排在 BeginSnapshot 之后时，A2 源码锁必须判红");
        }

        [Fact]
        public void Mutation_ChangeBeginSnapshotSignature_BreaksBothT4Locks_ProvingA2KeepsThemGreen()
        {
            string input = ReadCode(TrueBodyInputRel);
            string skillSystem = ReadCode(SkillSystemRel);
            // 正本（A2）：两锁均绿
            Assert.True(T4DurationTwoLocksHold(input, skillSystem), "A2 正本下 TrueBodyT4DurationRulesTests:125/126 两锁必须仍是绿的");

            // 变异：改 BeginSnapshot 签名（A1 方案 —— 加 SoulState 参数）⇒ 两锁必红
            string mutatedInput = input.Replace(BeginSnapshotSignature,
                "public static void BeginSnapshot(SoulState soul, float durationSeconds)");
            Assert.DoesNotContain(BeginSnapshotSignature, mutatedInput);
            Assert.False(T4DurationTwoLocksHold(mutatedInput, skillSystem),
                "改 BeginSnapshot 签名后 T4Duration:125 锁必须判红（这就是 A1 被否的理由）");

            // 变异：改调用点签名（改成传 soul 对象）⇒ T4Duration:126 锁必红
            string mutatedSkillSystem = skillSystem.Replace(BeginSnapshotCall,
                "TrueBodyWeakness.BeginSnapshot(soul, durationSeconds);");
            Assert.DoesNotContain(BeginSnapshotCall, mutatedSkillSystem);
            Assert.False(T4DurationTwoLocksHold(input, mutatedSkillSystem),
                "改调用点原句后 T4Duration:126 锁必须判红");
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        /// <summary>A2 宿主不变量：TrueBody 体内含 A2 清账句、排在 BeginSnapshot 之前、全文件恰一处。</summary>
        private static bool A2HostInvariant(string skillSystemCode)
        {
            string body;
            try
            {
                body = SourceLockKit.ExtractMethodBody(skillSystemCode, TrueBodyMethodSignature);
            }
            catch (Exception)
            {
                return false;
            }
            int clear = body.IndexOf(ClearWeakLine, StringComparison.Ordinal);
            int snapshot = body.IndexOf(BeginSnapshotCall, StringComparison.Ordinal);
            if (clear < 0 || snapshot < 0 || clear >= snapshot) return false;
            return CountOf(skillSystemCode, "RemoveBySourcePrefix(TrueBodyWeaknessRules.SourcePrefix)") == 1;
        }

        /// <summary>逐字复算 TrueBodyT4DurationRulesTests.cs:125/126 两条既有锁的断言条件。</summary>
        private static bool T4DurationTwoLocksHold(string trueBodyInputCode, string skillSystemCode)
        {
            return trueBodyInputCode.Contains(BeginSnapshotSignature)
                && skillSystemCode.Contains(BeginSnapshotCall);
        }

        private static StatusLedger SeedOtherEntries(StatusLedger ledger)
        {
            ledger.Apply(new StatusRequest
            {
                SourceKey = TrueBodyDmgKey,
                DisplayName = "真身·增伤",
                Stat = StatusStat.DamagePct,
                Value = OtherDamagePct,
                Duration = TrueBodySeconds
            }, EndNow);
            ledger.Apply(new StatusRequest
            {
                SourceKey = BeastMoveKey,
                DisplayName = "附体·移速",
                Stat = StatusStat.MoveSpeedPct,
                Value = OtherBeastMovePct,
                Duration = TrueBodySeconds
            }, EndNow);
            ledger.Apply(new StatusRequest
            {
                SourceKey = PassiveKey,
                DisplayName = "被动·护甲",
                Stat = StatusStat.ArmorPct,
                Value = OtherPassiveArmorPct,
                Duration = float.PositiveInfinity
            }, EndNow);
            return ledger;
        }

        /// <summary>照 TrueBodyWeakness.OnEnded 的写法把某剖面虚弱条目写进账本（同一 StatusRequest 口径）。</summary>
        private static int ApplyWeakness(StatusLedger ledger, string weaknessProfile,
            string profile = "", string category = "")
        {
            var spec = TrueBodyWeaknessRules.WeaknessFor(weaknessProfile, profile, category, TrueBodySeconds);
            Assert.NotNull(spec);
            int n = 0;
            foreach (var w in spec.Value.Stats)
            {
                ledger.Apply(new StatusRequest
                {
                    SourceKey = w.SourceKey,
                    DisplayName = w.DisplayName,
                    SourceLabel = "Tester",
                    Stat = w.Stat,
                    Value = w.Value,
                    Duration = spec.Value.DurationSeconds
                }, EndNow);
                n++;
            }
            return n;
        }

        private static string ReadRaw(string rel)
        {
            string path = Path.Combine(RepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar));
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string ReadCode(string rel)
        {
            return SourceLockKit.StripComments(ReadRaw(rel));
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return n;
                n++;
                at = hit + needle.Length;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
