using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // 工单 01：生产装配点源码锁——验证 dd_setsoul 与 SoulState.Reroll 确实路由到共享核心 SoulResetRules，
    // 且两变体差异（保留环触发补发钩子 / 全清不触发）与「序列内无视觉镜像广播」在宿主源码层面成立。
    // 只读宿主源码断言（宿主程序集引用 Unity，无法被测试项目直接加载；源码锁是本仓库既有先例）。
    public sealed class SoulResetRoutingLockTests
    {
        private static string DdSetSoulBody()
        {
            return ExtractMethodBody(ReadSource("src", "ConsoleCommands.cs"),
                "private static void DdSetSoul(Terminal.ConsoleEventArgs args)");
        }

        private static string DdClearSoulBody()
        {
            return ExtractMethodBody(ReadSource("src", "ConsoleCommands.cs"),
                "private static void DdClearSoul(Terminal.ConsoleEventArgs args)");
        }

        private static string RerollBody()
        {
            return ExtractMethodBody(ReadSource("src", "DouluoDalu.cs"),
                "public bool Reroll(string category)");
        }

        private static string AwakenBody()
        {
            return ExtractMethodBody(ReadSource("src", "DouluoDalu.cs"),
                "public WuhunDef Awaken(string category)");
        }

        private static string DdW16TestBody()
        {
            return ExtractMethodBody(ReadSource("src", "ConsoleCommands.cs"),
                "private static void DdW16Test(Terminal.ConsoleEventArgs args)");
        }

        [Fact]
        public void DdSetSoul_RoutesToSharedCore_AsFullClear()
        {
            string body = DdSetSoulBody();

            Assert.Contains("SoulResetRules.BuildPlan(SoulResetRules.Variant.FullClear)", body);
            Assert.Contains("SoulResetRules.Execute(plan, actions, new SoulResetAuditLog())", body);
            // 全清范围落地：技能/魂环/冷却三清
            Assert.Contains("s.LearnedSkills = \"\";", body);
            Assert.Contains("s.Rings = new List<AbsorbedRingRecord>();", body);
            Assert.Contains("s.Cooldowns = new Dictionary<int, float>();", body);
        }

        [Fact]
        public void Reroll_RoutesToSharedCore_AsFullClearReroll()
        {
            // 洗练 v2（2026-12-17 尘拍板）：旧口径「PreserveRings 保环保冷却」作废——
            // 新语义 = 清技能（含 slot7 真身槽）+ 清魂环 + 清冷却 + 契合减半 + 洗练次数+1 + 等级钳 10。
            string body = RerollBody();

            Assert.Contains("SoulResetRules.BuildPlan(SoulResetRules.Variant.FullClearReroll)", body);
            Assert.DoesNotContain("SoulResetRules.Variant.PreserveRings", body);
            Assert.Contains("SoulResetRules.Execute(plan, actions, new SoulResetAuditLog())", body);
            // 清项分支（三清）：技能 / 魂环 / 冷却
            Assert.Contains("if ((plan.Scope & SoulResetRules.ClearScope.Skills) != 0) LearnedSkills = \"\";", body);
            Assert.Contains("if ((plan.Scope & SoulResetRules.ClearScope.Rings) != 0) Rings = new List<AbsorbedRingRecord>();", body);
            Assert.Contains("if ((plan.Scope & SoulResetRules.ClearScope.Cooldowns) != 0) Cooldowns = new Dictionary<int, float>();", body);
            // 数值语义经核心单源常量落地（禁宿主另写 0.5/增量字面量）
            Assert.Contains("Mastery = SoulResetRules.ApplyMastery(Mastery, plan.Variant)", body);
            Assert.Contains("RerollCount = Math.Max(0, RerollCount + plan.RerollDelta)", body);
            // 等级钳 10 复用单源（禁自造 Lv.1 重置）
            Assert.Contains("SoulResetRules.SyncLevelAfterFullClear(Level, Exp, SoulState.ConfiguredMaxLevel, out int newLevel, out float newExp)", body);
            Assert.Contains("Level = newLevel;", body);
            Assert.Contains("Exp = newExp;", body);
            Assert.DoesNotContain("Level = 1;", body);
            // 先退真身再洗：不再真身期早退拒绝，end_true_body 步先于 apply
            Assert.DoesNotContain("武魂真身持续中", body);
            Assert.DoesNotContain("TrueBodyUntil", body);
            int end = body.IndexOf("EndTrueBodyHandler = () =>", System.StringComparison.Ordinal);
            int apply = body.IndexOf("ApplySoulIdentityHandler = () =>", System.StringComparison.Ordinal);
            Assert.True(end >= 0 && apply > end, "EndTrueBody 必须早于 ApplySoulIdentity（先退真身再洗）");
            // 材料语义不变（扣 10 木 10 石 + 石失败退木）
            Assert.Contains("ConsumePrefab(inv, AwakenRerollRules.RerollWoodPrefab, AwakenRerollRules.RerollWoodCost)", body);
            Assert.Contains("ConsumePrefab(inv, AwakenRerollRules.RerollStonePrefab, AwakenRerollRules.RerollStoneCost)", body);
        }

        [Fact]
        public void Reroll_NoSkillGrant_AndNoTrueBodyHealHook_DdSetSoul_DoesNotEither()
        {
            string reroll = RerollBody();
            string setSoul = DdSetSoulBody();

            // 2026-12-08 尘拍板（洗练终态 = 普通武魂技能 0 条）：不补发任何武魂技能；
            // 洗练 v2（2026-12-17 尘拍板）：环与技能（含 slot7 真身槽）全清 ⇒ 真身授槽钩子也一并下线。
            Assert.DoesNotContain("SkillSystem.EnsureTrueBodyAfterReroll", reroll);
            Assert.Contains("OnPreservedRingsHandler = () => false", reroll);
            // 换魂全清变体无洗练后钩子
            Assert.Contains("OnPreservedRingsHandler = () => false", setSoul);
        }

        [Fact]
        public void Reroll_Body_MustNotCallSupplementAfterReroll()
        {
            // 负锁（2026-12-08 尘拍板取消 D1 补发）：Reroll 方法体内不得出现补发入口——
            // 变异：把 SkillSystem.EnsureTrueBodyAfterReroll 改回补发调用 ⇒ 必红。
            // 只查方法体（不含方法外注释）；src/ 全仓的生产调用点另由 SkillGrantFromRingTests 锁为 0。
            string reroll = RerollBody();
            Assert.DoesNotContain("SupplementAfterReroll", reroll);
            Assert.DoesNotContain("PlanRerollSupplement", reroll);
            // 反向确认锁真的盯到方法体（不是空串假绿）
            Assert.True(reroll.Length > 2000, "Reroll 方法体提取失败（提取器改签名会得空串）");
        }

        [Fact]
        public void Reroll_V2_HasNoPreservedRingsHookStep_AndEndsTrueBodyBeforeClear()
        {
            string body = RerollBody();
            // 钩子步不接线：OnPreservedRingsHandler 恒 false，且方法体不含 EnsureTrueBodyAfterReroll
            int hook = body.IndexOf("OnPreservedRingsHandler = () => false", System.StringComparison.Ordinal);
            Assert.True(hook >= 0, "缺少 OnPreservedRingsHandler = () => false（洗练 v2 无钩子步）");
            Assert.DoesNotContain("EnsureTrueBodyAfterReroll", body);
            // 核心序列步骤契约：FullClearReroll 不含 preserved_rings_hook，end_true_body 在 apply_soul_id 之前
            var order = SoulResetRules.StepOrderFor(SoulResetRules.Variant.FullClearReroll);
            int end = System.Array.IndexOf(order, SoulResetRules.StepEndTrueBody);
            int apply = System.Array.IndexOf(order, SoulResetRules.StepApplySoulId);
            Assert.True(end >= 0 && apply > end);
            Assert.DoesNotContain(SoulResetRules.StepPreservedRingsHook, order);
        }

        [Fact]
        public void Reroll_FinalStateLog_AfterSaveStep_MachineReadable()
        {
            // 终态可观测（2026-12-08 尘拍板）：序列尾 save 步之后必打一行机器可读终态，
            // 格式单源在 Core（SoulResetRules.DescribeFinalState），宿主只调不拼串。
            // 宿主侧单点：LogFinalSoulState()（两条成功路径——未觉醒首次觉醒分支 / 序列成功——都打）。
            string body = RerollBody();
            int save = body.IndexOf("SaveHandler = () =>", System.StringComparison.Ordinal);
            int exec = body.IndexOf("SoulResetRules.Execute(plan, actions, new SoulResetAuditLog())", System.StringComparison.Ordinal);
            int log = body.LastIndexOf("LogFinalSoulState();", System.StringComparison.Ordinal);

            Assert.True(save >= 0 && exec >= 0, "缺少 save/Execute 锚点");
            Assert.True(log >= 0, "缺少终态日志调用（端内回归无一手证据）");
            Assert.True(log > exec, "序列尾的终态日志必须在 Execute 之后（否则打的是中间态）");
            // 未觉醒分支（首次觉醒 = 未觉醒洗练）也必须打：两条成功路径各一次
            Assert.Equal(2, CountOf(body, "LogFinalSoulState();"));

            // 格式真值在 Core 单源方法里（宿主不拼串）
            string helper = ExtractMethodBody(ReadSource("src", "DouluoDalu.cs"), "private void LogFinalSoulState()");
            Assert.Contains("LogInfo(SoulResetRules.DescribeFinalState(SoulId, RingsAbsorbed, LearnedSkills))", helper);
        }

        [Fact]
        public void Reroll_FinalStateLog_Format_SingleSourcedInCore()
        {
            // 格式真值行为锁（不用源码字面串自证）：空技能列表 ⇒ skills=0 + ids 为空；
            // 普通技能按列表顺序逗号拼接；真身（slot7 标记条目）不计入 skills，单独 truebody=1。
            string empty = SoulResetRules.DescribeFinalState("W01", 9, "");
            Assert.Equal("[SoulReset] final wuhun=W01 rings=9 skills=0 ids= truebody=0", empty);

            var skills = new List<SkillRefRecord>
            {
                SkillSlotRules.NewTrueBodyRecord("W01"),
                new SkillRefRecord { WuhunId = "W01", SkillId = "W01_A01", Name = "甲", Type = "active", Slot = 1, Order = 1 },
                new SkillRefRecord { WuhunId = "W01", SkillId = "W01_B02", Name = "乙", Type = "passive", Slot = 2, Order = 2 }
            };
            string line = SoulResetRules.DescribeFinalState("W01", 7, SoulSaveCodec.EncodeSkills(skills));
            Assert.Equal("[SoulReset] final wuhun=W01 rings=7 skills=2 ids=W01_A01,W01_B02 truebody=1", line);

            // 只带真身（洗练后 ≥7 环的终态）⇒ skills=0，真身单列
            string onlyTrueBody = SoulResetRules.DescribeFinalState("W02", 9,
                SoulSaveCodec.EncodeSkills(new List<SkillRefRecord> { SkillSlotRules.NewTrueBodyRecord("W02") }));
            Assert.Equal("[SoulReset] final wuhun=W02 rings=9 skills=0 ids= truebody=1", onlyTrueBody);
        }

        [Fact]
        public void Reroll_PreClearLearnedSkills_BeforeSequence_ForTrueBodyPunishmentSemantics()
        {
            // Spec MIN-A 位置锁：序列前预清行（行首锚定的独立行，区别于 apply 步 scope 分支的条件式）
            // 必须在 BuildPlan/Execute 之前——否则 EndTrueBody 对旧魂技写全 CD 惩罚进 Cooldowns，
            // 保留环变体不清 CD，新武魂会继承惩罚 CD（违反「洗练后无全 CD 惩罚残留」旧语义）。
            // 删预清行的变异必须真红（apply 分支的 "LearnedSkills = \"\";" 不满足行首锚定）。
            string body = RerollBody();
            int preClear = body.IndexOf("\n            LearnedSkills = \"\";", System.StringComparison.Ordinal);
            int buildPlan = body.IndexOf("var plan = SoulResetRules.BuildPlan(SoulResetRules.Variant.FullClearReroll)", System.StringComparison.Ordinal);

            Assert.True(preClear >= 0, "序列前预清行丢失（EndTrueBody 全 CD 惩罚会落到新武魂）");
            Assert.True(buildPlan >= 0, "缺少 BuildPlan 锚点");
            Assert.True(preClear < buildPlan, "预清必须在序列执行之前（否则 EndTrueBody 惩罚 CD 生效）");
        }

        [Fact]
        public void ResetSequence_UnitySteps_WiredInBothVariants()
        {
            string reroll = RerollBody();
            string setSoul = DdSetSoulBody();

            foreach (var body in new[] { reroll, setSoul })
            {
                // 退附体（附体退出 + 兽魂爪硬还原）
                Assert.Contains("BeastForm.Exit", body);
                Assert.Contains("SkillSystem.RestoreClaws", body);
                // 收魂绑装备 / 结束真身 / 清槽重绑
                Assert.Contains("SkillSystem.RemoveSoulboundGear", body);
                Assert.Contains("SkillSystem.EndTrueBody", body);
                Assert.Contains("SkillSlotRebindRuntime.Clear", body);
            }
        }

        [Fact]
        public void ResetCommands_ContainNoVisualMirrorBroadcast_MidSequence()
        {
            // 工单 01 范围 5：视觉镜像（dd_vis_* ZDO）不广播中间态。
            // ZDO 写入只有 CoopSyncManager.TickVisualMirror（主循环 0.25s 节流）与 ForceVisualSync（探针/面板）两个入口；
            // 换魂命令必须零广播调用——序列同步执行完，镜像由下一个节流拍读取终态。
            string reroll = RerollBody();
            string setSoul = DdSetSoulBody();

            Assert.DoesNotContain("ForceVisualSync", reroll);
            Assert.DoesNotContain("TickVisualMirror", reroll);
            Assert.DoesNotContain("ForceVisualSync", setSoul);
            Assert.DoesNotContain("TickVisualMirror", setSoul);
        }

        [Fact]
        public void ResetSequence_SaveHandler_IsSingleTailSave_CountLock()
        {
            // 命令体内落盘调用计数锁（变异⑤：序列前插一次 Save() 必须变红）。
            // 取值依据：Reroll 方法体内只有 SaveHandler 一处 Save()（序列尾 save 步）；补发钩子链内的自发落盘
            // （SkillSystem.EnsureTrueBody 真身自愈，≥7 环触发，既有行为）不落在命令文本内、不计入。
            // DdSetSoul = 2：来自「序列路径 SaveHandler」与「同武魂重设分支」两条互斥分支各一次（换魂序列路径实为 1 次）；
            // 两分支在同一方法体内所以计数为 2，非同一路径落盘两次。
            // 维护注意：本锁为纯文本计数，两条命令方法体内的注释严禁写 Save() 字样（含回炉披露注释），否则误红。
            Assert.Equal(1, CountOf(RerollBody(), "Save()"));
            Assert.Equal(2, CountOf(DdSetSoulBody(), "Save()"));
        }

        // ---------- MIN-1：清范围单源双向锁（核心 scope ↔ 宿主清项分支集合相等） ----------

        private static bool HasScopeBranch(string body, string flagName)
        {
            return body.IndexOf("plan.Scope & SoulResetRules.ClearScope." + flagName, System.StringComparison.Ordinal) >= 0;
        }

        [Fact]
        public void FullClear_AssemblyPoint_ClearsExactlyCoreScope_Bidirectional()
        {
            var core = SoulResetRules.ScopeFor(SoulResetRules.Variant.FullClear);
            string body = DdSetSoulBody();

            // 双向：核心丢标志（变异：删 FullClearScope 的 Cooldowns）或宿主多/少写清项分支，都红
            Assert.Equal(core.HasFlag(SoulResetRules.ClearScope.Skills), HasScopeBranch(body, "Skills"));
            Assert.Equal(core.HasFlag(SoulResetRules.ClearScope.Rings), HasScopeBranch(body, "Rings"));
            Assert.Equal(core.HasFlag(SoulResetRules.ClearScope.Cooldowns), HasScopeBranch(body, "Cooldowns"));
            Assert.True(core.HasFlag(SoulResetRules.ClearScope.Skills));
            Assert.True(core.HasFlag(SoulResetRules.ClearScope.Rings));
            Assert.True(core.HasFlag(SoulResetRules.ClearScope.Cooldowns));
        }

        [Fact]
        public void FullClearReroll_AssemblyPoint_ClearsExactlyCoreScope_Bidirectional()
        {
            var core = SoulResetRules.ScopeFor(SoulResetRules.Variant.FullClearReroll);
            string body = RerollBody();

            // 洗练 v2：技能/魂环/冷却三清；宿主若多/少写清项分支（或核心多/丢标志）都红
            Assert.Equal(core.HasFlag(SoulResetRules.ClearScope.Skills), HasScopeBranch(body, "Skills"));
            Assert.Equal(core.HasFlag(SoulResetRules.ClearScope.Rings), HasScopeBranch(body, "Rings"));
            Assert.Equal(core.HasFlag(SoulResetRules.ClearScope.Cooldowns), HasScopeBranch(body, "Cooldowns"));
            Assert.True(core.HasFlag(SoulResetRules.ClearScope.Skills));
            Assert.True(core.HasFlag(SoulResetRules.ClearScope.Rings));
            Assert.True(core.HasFlag(SoulResetRules.ClearScope.Cooldowns));
        }

        // ---------- MAJ-1：换魂全清必须当场同步降级（尘拍板，防读档静默钳级不可逆） ----------

        [Fact]
        public void DdSetSoul_FullClear_SyncsLevelDownToCap_WithAuditAndCompensate()
        {
            string body = DdSetSoulBody();

            // 降级同步走核心单源纯函数（口径 = dd_trimrings：等级 > 新上限 → 钳到上限 + Exp 清零）
            Assert.Contains("SoulResetRules.SyncLevelAfterFullClear(s.Level, s.Exp, SoulState.ConfiguredMaxLevel, out int newLevel, out float newExp)", body);
            Assert.Contains("s.Level = newLevel", body);
            Assert.Contains("s.Exp = newExp", body);
            // 必须留审计日志（降级不可逆，写日志留痕）
            Assert.Contains("同步降级 Lv\" + levelBefore", body);
            // 补偿必须还原等级/Exp（save 步失败回滚时不残留降级半态）
            Assert.Contains("s.Level = prevLevel", body);
            Assert.Contains("s.Exp = prevExp", body);
        }

        // ---------- 清回未觉醒态（dd_clearsoul：回归「三卡觉醒流」前置 + 管理员重置） ----------


        [Fact]
        public void DdClearSoul_CompensateRestoresIdentityAndBones_AndKeepsFullClearLevelRule()
        {
            string body = DdClearSoulBody();

            // 停机补偿必须还原全部被改字段（Bones/RerollCount 是本命令新增清项，漏还原就会留半态）
            string[] anchors =
            {
                "s.SoulId = prevId;", "s.SoulCategory = prevCategory;", "s.ModelTier = prevTier;",
                "s.Mastery = prevMastery;", "s.RerollCount = prevRerolls;", "s.Bones = prevBones;",
                "s.TuneTable = prevTune;", "s.Level = prevLevel;", "s.Exp = prevExp;"
            };
            foreach (string anchor in anchors)
            {
                Assert.Contains(anchor, body);
            }
            // 等级口径与 dd_setsoul / dd_trimrings 一致（环清零 ⇒ 上限回落 ⇒ 同步降级），禁自造 Lv1 重置
            Assert.Contains("SoulResetRules.SyncLevelAfterFullClear(s.Level, s.Exp, SoulState.ConfiguredMaxLevel, out int newLevel, out float newExp)", body);
            Assert.DoesNotContain("s.Level = 1;", body);
        }

        [Fact]
        public void DdClearSoul_RegisteredAsAdminCheat_NotReadOnly()
        {
            string console = ReadSource("src", "ConsoleCommands.cs");

            // 有副作用（改存档字段）⇒ 必须走 RegisterAdminCheat 作弊门禁，禁挂只读口
            Assert.Contains("RegisterAdminCheat(\"dd_clearsoul\"", console);
            Assert.DoesNotContain("RegisterReadOnly(\"dd_clearsoul\"", console);
            // 注册必须指向本命令处理器（挂错方法编译过但端内无行为）
            Assert.Contains(", DdClearSoul);", console);
        }

        // ---------- 终态清空的绕过口（2026-12-08 同批小改） ----------

        [Fact]
        public void Awaken_ClearsLearnedSkills_BeforeSoulIdWrite()
        {
            // 绕过口①：Awaken 以前不碰 LearnedSkills，而 Reroll 的未觉醒分支直接转调它 ⇒
            // 「未觉醒洗练」会把上一个武魂的魂技带进新武魂（违背 0 条口径）。
            // 锁法：清行必须在 SoulId 写入之前（顺序类缺陷，反着写等于白写）+ 清后同步清精调孤儿。
            string body = AwakenBody();
            int clear = body.IndexOf("LearnedSkills = \"\";", System.StringComparison.Ordinal);
            int write = body.IndexOf("SoulId = def.Id;", System.StringComparison.Ordinal);

            Assert.True(clear >= 0, "Awaken 缺失 LearnedSkills 清空（未觉醒洗练会残留旧魂技）");
            Assert.True(write >= 0, "缺少 SoulId 写入锚点");
            Assert.True(clear < write, "LearnedSkills 清空必须早于 SoulId 写入");
            Assert.Contains("TuneInvestmentRuntime.PruneOrphans(this);", body);
        }

        [Fact]
        public void DdW16Test_RestoresOriginalSoul_InFinally()
        {
            // 绕过口②：dd_w16test 以前直改 SoulId+Save 不还原，等于「换魂不清技能」的探针，
            // 跑一次就把角色永久变成 W16（技能/环还是原武魂的）。
            // 锁法：快照原武魂 + finally 内还原（同 dd_w16ally 写法），且还原必须真的在 finally 块里。
            string body = DdW16TestBody();
            Assert.Contains("string origSoulId = null;", body);
            Assert.Contains("origSoulId = soul.SoulId;", body);
            Assert.Contains("soulNow.SoulId = origSoulId;", body);

            int finallyAt = body.IndexOf("finally", System.StringComparison.Ordinal);
            int restoreAt = body.IndexOf("soulNow.SoulId = origSoulId;", System.StringComparison.Ordinal);
            Assert.True(finallyAt >= 0, "dd_w16test 缺 finally 块");
            Assert.True(restoreAt > finallyAt, "原武魂还原必须在 finally 块内（否则中途 return/异常就丢还原）");
            // 还原必须落盘（只改内存等于没还原）
            Assert.Contains("soulNow.SoulCategory = origCategory;", body);
        }

        // ---------- helpers ----------

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, System.StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        private static string ExtractMethodBody(string text, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(text, signature);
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
