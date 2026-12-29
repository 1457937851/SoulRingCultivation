using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // 真身攻击模板 P2-R1 · **宿主面源码锁**（宿主带 Unity 依赖，离线跑不了行为，用真实文本子串钉不变量）。
    //
    // 本单修的是三件「静默坏掉最难查」的事，各配一条锁：
    //   ⑦ 层掩码兜底必须补满**五张**（只补三张会让原版收割/铲雪工具整会话失效，因为原版闸只看第一张）；
    //   ⑧ 执行前必须**同时**克隆 `Attack` 与武器 `ItemData`（只克隆前者 ⇒ 写 prefab 共享 `m_lastAttackTime`
    //      ⇒ 同种怪新孵化首击延迟约 2s）；
    //   ⑨ 投射物口径必须如实写「`m_projectileBursts != 1` ⇒ 一发都不发」（错写成「只发第一发」会误导 P3）；
    //   ⑩ 探针 `dd_atkflags` 必须只读（`RegisterReadOnly`、零字段写入、零 Instantiate）且每 catch 都告警。
    public sealed class BeastAttackFlagsProbeLockTests
    {
        // ============================================================================================
        // ⑦ 层掩码兜底补齐（R1-1，审察 C1）
        // ============================================================================================

        /// <summary>
        /// 锁⑦：五张掩码必须**逐字照抄**原版字面量（`Attack.cs:372-376`）。层名写错/自己发明 =
        /// 兜底初始化的掩码与原版不一致 ⇒ 收割/铲雪判定命中集悄悄变了，且不报错。
        /// </summary>
        [Fact]
        public void SourceLock07_AllFiveMasksInitialisedVerbatim()
        {
            string runtime = ReadSource("src", "BeastAttackRuntime.cs");
            // 三张战斗掩码（原就已补，锁住防删）
            Assert.Contains("LayerMask.GetMask(\"Default\", \"static_solid\", \"Default_small\", \"piece\", \"piece_nonsolid\",",
                runtime, StringComparison.Ordinal);
            Assert.Contains("\"terrain\", \"character\", \"character_net\", \"character_ghost\", \"hitbox\", \"character_noenv\", \"vehicle\");",
                runtime, StringComparison.Ordinal);
            // 两张射线掩码（本次新增，:375-376 逐字）
            Assert.Contains("m_harvestRayMask = LayerMask.GetMask(\"piece\", \"piece_nonsolid\", \"item\");",
                runtime, StringComparison.Ordinal);
            Assert.Contains("m_snowShovelRayMask = LayerMask.GetMask(\"piece\", \"piece_nonsolid\", \"item\", \"terrain\");",
                runtime, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁⑦-b：`EnsureReady` 的闸必须覆盖到后两张 —— 否则第一张非 0 就 return，原版那道
        /// `if (m_attackMask == 0)`（:370）从此永远不成立 ⇒ 后两张恒 0 ⇒ 原版工具静默失效。
        /// 同时锁「先判闸、后写入」（顺序错了 = 每次都重算，虽幂等但会刷日志）。
        /// </summary>
        [Fact]
        public void SourceLock07b_GateCoversAllFiveAndRunsFirst()
        {
            string runtime = ReadSource("src", "BeastAttackRuntime.cs");
            Assert.Contains("&& m_harvestRayMask != 0 && m_snowShovelRayMask != 0) return;", runtime,
                StringComparison.Ordinal);

            int gate = runtime.IndexOf("&& m_harvestRayMask != 0 && m_snowShovelRayMask != 0) return;",
                StringComparison.Ordinal);
            int write = runtime.IndexOf("m_harvestRayMask = LayerMask.GetMask(", StringComparison.Ordinal);
            Assert.True(gate >= 0, "五张掩码的闸缺失");
            Assert.True(write > gate, "闸必须早于写入（先判后写）");
        }

        // ============================================================================================
        // ⑧ 武器 ItemData 克隆（R1-2，审察 C2）
        // ============================================================================================

        /// <summary>
        /// 锁⑧：不仅要 `Attack.Clone()`，武器也要 `ItemData.Clone()`，且**必须早于** `StartWithoutAnimation`
        /// （Clone 在调用之后 = 用克隆的名义执行共享引用，和没克隆一样）。
        /// </summary>
        [Fact]
        public void SourceLock08_WeaponClonedBeforeExecute()
        {
            string runtime = ReadSource("src", "BeastAttackRuntime.cs");
            Assert.Contains("ItemDrop.ItemData weapon = entry.Weapon.Clone();", runtime, StringComparison.Ordinal);
            int clone = runtime.IndexOf("entry.Weapon.Clone();", StringComparison.Ordinal);
            int start = runtime.IndexOf(".StartWithoutAnimation(", StringComparison.Ordinal);
            Assert.True(clone >= 0, "武器克隆缺失");
            Assert.True(start > clone, "武器克隆必须早于 StartWithoutAnimation");
        }

        /// <summary>
        /// 锁⑧-b：入队/结算用的武器必须是**克隆体**。若 `s_pending[...].Weapon = entry.Weapon;` 复辟，
        /// `weapon.m_lastAttackTime`（`Attack.cs:464`）就会写回 prefab 共享件，同种怪新孵化首击延迟约 2s。
        /// </summary>
        [Fact]
        public void SourceLock08b_PendingHoldsCloneNotShared()
        {
            string runtime = ReadSource("src", "BeastAttackRuntime.cs");
            Assert.Contains("s_pending[slot].Weapon = weapon;", runtime, StringComparison.Ordinal);
            Assert.DoesNotContain("s_pending[slot].Weapon = entry.Weapon;", runtime, StringComparison.Ordinal);
            // 结算路径只许读队列里的克隆体（Fire 不得回头读 entry.Weapon）
            string fire = Slice(runtime, "private static void Fire(Player player, int index)",
                "private static int Allocate()");
            Assert.Contains("s_pending[index].Weapon", fire, StringComparison.Ordinal);
            Assert.DoesNotContain("entry.Weapon", fire, StringComparison.Ordinal);
        }

        // ============================================================================================
        // ⑨ 投射物口径（R1-3，审察 C3）
        // ============================================================================================

        /// <summary>
        /// 锁⑨：口径必须写成「`m_projectileBursts != 1` ⇒ 一发都不发」，并点名两条代码依据
        /// （`ProjectileAttackTriggered` 只在 ==1 时当场发弹、多发靠 `UpdateProjectile` 而克隆永不进 Update）。
        /// </summary>
        [Fact]
        public void SourceLock09_ProjectileStatementIsAccurate()
        {
            string runtime = ReadSource("src", "BeastAttackRuntime.cs");
            Assert.Contains("一发都不发", runtime, StringComparison.Ordinal);
            Assert.Contains("ProjectileAttackTriggered", runtime, StringComparison.Ordinal);
            Assert.Contains("UpdateProjectile", runtime, StringComparison.Ordinal);
            // 「只发第一发」只允许作为**被否定的旧口径**出现（紧跟在上面的否定句里），不许作为结论句
            Assert.DoesNotContain("只发第一发（", runtime, StringComparison.Ordinal);
        }

        // ============================================================================================
        // ⑩ 探针只读纪律（新增命令）
        // ============================================================================================

        /// <summary>
        /// 锁⑩：`dd_atkflags` 只能是 `RegisterReadOnly`（探针改了字段/拉了客户端行为就不再是探针）。
        /// </summary>
        [Fact]
        public void SourceLock10_ProbeIsRegisteredReadOnly()
        {
            string cmd = ReadSource("src", "ConsoleCommands.cs");
            Assert.Contains("RegisterReadOnly(\"dd_atkflags\"", cmd, StringComparison.Ordinal);
            Assert.DoesNotContain("RegisterAdminCheat(\"dd_atkflags\"", cmd, StringComparison.Ordinal);
            Assert.Contains("BeastAttackFlagsProbe.Run(args);", cmd, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁⑩-b：探针实现体必须零写入零克隆零 Instantiate，且只读主手
        /// （`m_secondaryAttack` 全库禁读：22 兽的副手都是未配置默认值）。
        /// </summary>
        [Fact]
        public void SourceLock10b_ProbeOnlyReads()
        {
            string probe = ReadSource("src", "BeastAttackFlagsProbe.cs");
            Assert.DoesNotContain(".Instantiate(", probe, StringComparison.Ordinal);
            // 针带左括号 = 真实调用点；注释里提方法名（说清为什么探针不执行）不算违规
            Assert.DoesNotContain("StartWithoutAnimation(", probe, StringComparison.Ordinal);
            Assert.DoesNotContain(".Clone()", probe, StringComparison.Ordinal);
            Assert.DoesNotContain(".m_secondaryAttack", probe, StringComparison.Ordinal);
            // 16 个被读的字段一个都不许被写（前导点 = 真实字段访问；对象初始化器里是 `X = atk.m_X`，不命中）
            string[] fields =
            {
                "m_projectileBursts", "m_bowDraw", "m_ammoType", "m_attach", "m_loopingAttack",
                "m_attackKillsSelf", "m_selfDamage", "m_consumeItem", "m_requiresReload", "m_toggleFlying",
                "m_attackEitr", "m_attackHealth", "m_attackStamina", "m_harvest", "m_snowShovel", "m_attackOriginJoint",
            };
            foreach (string f in fields)
            {
                Assert.DoesNotContain("." + f + " =", probe, StringComparison.Ordinal);
                Assert.DoesNotContain("." + f + " +=", probe, StringComparison.Ordinal);
                Assert.DoesNotContain("." + f + "++", probe, StringComparison.Ordinal);
            }
        }

        /// <summary>
        /// 锁⑩-c：探针必须把 16 个字段全部读出来（少一个就是静默漏报），弹药类型从 **shared** 取
        /// （`Attack` 上没有 `m_ammoType`，`ItemDrop.cs:282` 才是真源），骨骼名同样不许漏。
        /// </summary>
        [Fact]
        public void SourceLock10c_ProbeReadsAllSixteenFields()
        {
            string probe = ReadSource("src", "BeastAttackFlagsProbe.cs");
            string[] reads =
            {
                "atk.m_projectileBursts", "atk.m_bowDraw", "shared.m_ammoType", "atk.m_attach",
                "atk.m_loopingAttack", "atk.m_attackKillsSelf", "atk.m_selfDamage", "atk.m_consumeItem",
                "atk.m_requiresReload", "atk.m_toggleFlying", "atk.m_attackEitr", "atk.m_attackHealth",
                "atk.m_attackStamina", "atk.m_harvest", "atk.m_snowShovel", "atk.m_attackOriginJoint",
            };
            foreach (string r in reads)
            {
                Assert.Contains(r, probe, StringComparison.Ordinal);
            }
        }

        /// <summary>
        /// 锁⑩-d：每个 catch 体内必须有直接 `LogWarning`（Gate b 的空/静默 catch 棘轮同理：
        /// 探针吞掉异常等于「查了但什么都没说」），且终端与 `LogOutput.log` 双写。
        /// </summary>
        [Fact]
        public void SourceLock10d_EveryCatchWarnsAndOutputIsDual()
        {
            string probe = ReadSource("src", "BeastAttackFlagsProbe.cs");
            int catches = CountOf(probe, "catch (");
            int warns = CountOf(probe, "DouluoPlugin.Log.LogWarning(");
            Assert.True(catches >= 1, "探针至少要有一次 try/catch（读 prefab 数据要容错）");
            Assert.Equal(catches, warns);
            Assert.Contains("t.AddString(line);", probe, StringComparison.Ordinal);
            Assert.Contains("DouluoPlugin.Log.LogInfo(line);", probe, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁⑩-e：`all` 模式必须按 `AppliesTo` 过滤（随机池黑名单兽不得出现；BA5 起 Boss 纳入），
        /// 且单只模式找不到 prefab / 无 Humanoid 都要打一行原因后返回（不许静默空输出）。
        /// </summary>
        [Fact]
        public void SourceLock10e_AllModeFiltersThroughAppliesTo()
        {
            string probe = ReadSource("src", "BeastAttackFlagsProbe.cs");
            Assert.Contains("if (!MonsterAttackTemplateRules.AppliesTo(soulId)) continue;", probe, StringComparison.Ordinal);
            Assert.Contains("PhantomRules.KnownSoulIds", probe, StringComparison.Ordinal);
            Assert.Contains("找不到 prefab", probe, StringComparison.Ordinal);
            Assert.Contains("prefab 无 Humanoid", probe, StringComparison.Ordinal);
            Assert.Contains("世界未就绪", probe, StringComparison.Ordinal);
            // 武器池取件机制必须与运行期**同源**：禁在探针里另写一套档位判据/取件循环
            // （2026-12-07 修正：探针旧版自带一份 ItemsFor 三档 switch ⇒ 与读池器分叉）
            Assert.Contains("BeastAttackPool.ReadTiers(", probe, StringComparison.Ordinal);
            Assert.Contains("BeastAttackPool.CollectItems(", probe, StringComparison.Ordinal);
            Assert.Contains("MonsterAttackTemplateRules.ResolvePoolSources(", probe, StringComparison.Ordinal);
            Assert.Contains("MonsterAttackTemplateRules.DescribeSources(", probe, StringComparison.Ordinal);
            // 档位字段一个都不许在探针里直接读（读了就说明又长了第二套取件逻辑）
            Assert.DoesNotContain("m_defaultItems", probe, StringComparison.Ordinal);
            Assert.DoesNotContain("m_randomWeapon", probe, StringComparison.Ordinal);
            Assert.DoesNotContain("m_randomArmor", probe, StringComparison.Ordinal);
            Assert.DoesNotContain("m_randomShield", probe, StringComparison.Ordinal);
            Assert.DoesNotContain("m_randomSets", probe, StringComparison.Ordinal);
            Assert.DoesNotContain("m_randomItems", probe, StringComparison.Ordinal);
            Assert.DoesNotContain("m_unarmedWeapon", probe, StringComparison.Ordinal);
            // 判据与文本格式必须走 Core 单源
            Assert.Contains("MonsterAttackFlagsRules.IsDangerous(", probe, StringComparison.Ordinal);
            Assert.Contains("MonsterAttackFlagsRules.LineBursts(", probe, StringComparison.Ordinal);
            Assert.Contains("MonsterAttackFlagsRules.LineCost(", probe, StringComparison.Ordinal);
            Assert.Contains("MonsterAttackFlagsRules.DangerSuffix(", probe, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁⑩-f：`all` 模式的宇宙必须恰好是**30 只**（22 在册兽＋8 Boss，BA5 起）。`PhantomRules.KnownSoulIds` 是 28 B + 8 S，
        /// 过了 `AppliesTo` 只应剩 30（6 只随机池黑名单被筛掉；Boss BA5 起纳入）—— 这条锁住「探针 all 实际扫了多少只」，
        /// 总表被改而探针跟着静默变窄/变宽会骗过端内核对。
        /// </summary>
        [Fact]
        public void SourceLock10f_AllModeUniverseIsThirty()
        {
            int count = 0;
            foreach (string soulId in DouluoDalu.PhantomRules.KnownSoulIds)
            {
                if (DouluoDalu.MonsterAttackTemplateRules.AppliesTo(soulId)) count++;
            }
            Assert.Equal(30, count);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static string Slice(string text, string startNeedle, string endNeedle)
        {
            int start = text.IndexOf(startNeedle, StringComparison.Ordinal);
            Assert.True(start >= 0, "切片起点缺失：" + startNeedle);
            int end = text.IndexOf(endNeedle, start, StringComparison.Ordinal);
            Assert.True(end > start, "切片终点缺失：" + endNeedle);
            return text.Substring(start, end - start);
        }

        private static int CountOf(string text, string needle)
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

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
