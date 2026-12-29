using System;

namespace DouluoDalu
{
    // ============================================================================================
    // B8（2026-12-18，mp-world-store spec §4.3 B / §8-B8 / D26）：19 条「直接写魂数据的管理命令」
    // 的请求链路由纯规则（判据单源；宿主 src/WorldAdminCommandHost.cs 只照判据落动作）。
    //
    //   清单 = 02 §A1-a 实核的 19 条 RegisterAdminCheat 命令（全在 src/ConsoleCommands.cs）：
    //     dd_xp / dd_absorb / dd_awaken / dd_reroll / dd_mastery / dd_tune / dd_absorbring / dd_moveskill /
    //     dd_spiritfull / dd_learnbyname / dd_clearcd / dd_setspirit / dd_setsoul / dd_clearsoul /
    //     dd_learnskill / dd_clearskills / dd_w16test / dd_w16ally / dd_trimrings
    //
    //   · 命令名与回显字面一律不动（regression 220 条带 dd_ 断言的前提，spec §9.5）：
    //     本批只改「底层载体」——写点唯一出口 SoulState.Save() → WorldProfileRuntime.Commit（B4）。
    //   · 服务器支（单机 / 房主 / 专用服 = 服务器进程）：命令本地应用后 Save→Commit 直接写进世界档案
    //     工作字典（= 直接 Apply），命令完成后由宿主接 WorldProfileRuntime.FlushForced() 立即落盘
    //     （B2 移交 #2「任何管理员 mutation 成功后 FlushForced」）。
    //   · 客机支：本地乐观应用后 Save→Commit（客机乐观分支）→ WorldMutationRuntime.OnClientCommit
    //     差量推意图 → 发 DdWorldMutation（B5 权威写协议）；无对应 op 的命令诚实打一次日志（禁静默，
    //     B5 §六.b 缺口，B9 受控扩展补 Mastery/RemoveRing 等 op）。
    //   · 零 Unity / BepInEx 依赖 ⇒ 离线 xUnit 直测（tests/AdminWorldCommandRulesTests.cs）。
    // ============================================================================================

    /// <summary>管理员写魂命令的请求链路由（二选一，fail-closed 由服务器进程判据决定）。</summary>
    public enum AdminWorldCommandRoute
    {
        /// <summary>服务器支（单机 / 房主 / 专用服）：直接本地应用 + 强制落盘。</summary>
        ServerDirect = 0,
        /// <summary>客机支：本地乐观应用后经 B5 权威写协议发 mutation 意图（客机管理员也得经服务器）。</summary>
        ClientMutation = 1
    }

    public static class AdminWorldCommandRules
    {
        /// <summary>19 条直接写魂数据的管理命令条数（spec §4.3 B / 02 §A1-a 实核；与 ConsoleCommands 注册表硬钉）。</summary>
        public const int WorldDataCommandCount = 19;

        /// <summary>02 §A1-a 实核的 19 条命令名（增删/改名必须同批同步本表 + ConsoleCommands.cs + 测试锁）。</summary>
        public static readonly string[] WorldDataCommandNames =
        {
            "dd_xp", "dd_absorb", "dd_awaken", "dd_reroll", "dd_mastery",
            "dd_tune", "dd_absorbring", "dd_moveskill", "dd_spiritfull", "dd_learnbyname",
            "dd_clearcd", "dd_setspirit", "dd_setsoul", "dd_clearsoul", "dd_learnskill",
            "dd_clearskills", "dd_w16test", "dd_w16ally", "dd_trimrings"
        };

        /// <summary>是否 19 条之一（Ordinal 精确匹配）。</summary>
        public static bool IsWorldDataCommand(string commandName)
        {
            if (string.IsNullOrEmpty(commandName)) return false;
            for (int i = 0; i < WorldDataCommandNames.Length; i++)
            {
                if (string.Equals(WorldDataCommandNames[i], commandName, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>路由判据：服务器进程（单机/房主/专用服）⇒ ServerDirect；否则 ⇒ ClientMutation。</summary>
        public static AdminWorldCommandRoute DecideRoute(bool isServerProcess)
        {
            return isServerProcess ? AdminWorldCommandRoute.ServerDirect : AdminWorldCommandRoute.ClientMutation;
        }

        /// <summary>
        /// 服务器支命令完成后是否强制落盘：仅服务器进程且世界档案可写（只读/损坏态不写盘，脏标保留下次重试）。
        /// </summary>
        public static bool ShouldFlushAfterServerCommand(bool isServerProcess, bool worldStoreWritable)
        {
            return isServerProcess && worldStoreWritable;
        }

        /// <summary>
        /// 命令 → 权威写 op 码（0 = 尚无对应 op）。B9 受控扩展已补 dd_mastery→OpSetMastery /
        /// dd_trimrings→OpRemoveRing；剩余 3 条 debug 命令（dd_clearsoul / dd_w16test / dd_w16ally）
        /// 按 B8 O9 裁决诚实登记为限制（不进 op 表）。
        /// 用途：客机支判断「差量能否被 B5 推成意图」与诚实登记，不用于替命令重算参数（结果归服务器算）。
        /// </summary>
        public static int MapOp(string commandName)
        {
            switch (commandName)
            {
                case "dd_xp": return WorldMutationOps.OpAddExp;
                case "dd_absorb": return WorldMutationOps.OpAbsorbRing;
                case "dd_absorbring": return WorldMutationOps.OpAbsorbRing;
                case "dd_awaken": return WorldMutationOps.OpAwaken;
                case "dd_reroll": return WorldMutationOps.OpReroll;
                case "dd_setsoul": return WorldMutationOps.OpSwitchSoul;
                case "dd_clearskills": return WorldMutationOps.OpClearSkillsAll;
                case "dd_moveskill": return WorldMutationOps.OpMoveSkillSlot;
                case "dd_learnskill": return WorldMutationOps.OpGrantSkill;
                case "dd_learnbyname": return WorldMutationOps.OpGrantSkill;
                case "dd_tune": return WorldMutationOps.OpTuneSet;
                case "dd_clearcd": return WorldMutationOps.OpClearCooldowns;
                case "dd_setspirit": return WorldMutationOps.OpSetSpirit;
                case "dd_spiritfull": return WorldMutationOps.OpSetSpirit;
                case "dd_mastery": return WorldMutationOps.OpSetMastery;
                case "dd_trimrings": return WorldMutationOps.OpRemoveRing;
                default: return 0;
            }
        }

        /// <summary>该命令在 B5 15 个 op 里是否有可承载的 op。</summary>
        public static bool HasMutationOp(string commandName)
        {
            return MapOp(commandName) != 0;
        }

        /// <summary>该命令映射到的 op 是否属弱权威（P9-a：Spirit/Cooldowns 本地执行 + 周期上报 + 域夹取）。</summary>
        public static bool IsWeakOpForCommand(string commandName)
        {
            int op = MapOp(commandName);
            return op != 0 && WorldMutationRateLimit.IsWeakOp(op);
        }

        /// <summary>无 op 命令清单（客机支只活乐观副本 ⇒ 必须诚实登记，禁静默；B9 受控扩展消解）。</summary>
        public static string[] CommandsWithoutMutationOp()
        {
            var list = new System.Collections.Generic.List<string>();
            for (int i = 0; i < WorldDataCommandNames.Length; i++)
            {
                if (!HasMutationOp(WorldDataCommandNames[i])) list.Add(WorldDataCommandNames[i]);
            }
            return list.ToArray();
        }

        // ========================================================================================
        // C3（mp-world-store issue 15 / ingame-b4 裁决 §4，2026-12-18 尘拍板修）：只读态诚实拒绝
        //   损坏/云端/通道异常导致 WorldProfileRuntime.IsReadOnly 时，19 条写魂管理命令必须于命令体
        //   首行拒绝并回显本单源串——禁止「回显成功但内存/落盘未生效」（dd_xp 假成功），也禁止
        //   「内存改了但落盘被拒、重进即丢」（dd_setsoul）。正常态命令名与回显字面零改动。
        // ========================================================================================

        /// <summary>只读拒绝回显前缀（单源；与其余 dd_ 回显同前缀）。</summary>
        public const string ReadOnlyRefusalPrefix = "dd: ";

        /// <summary>只读拒绝尾注单源：明确告知本次改动不会生效、不会保存。</summary>
        public const string ReadOnlyRefusalSuffixZh = "（本次改动未生效、不会保存）";

        /// <summary>只读人话为空时的兜底句（fail-honest：绝不回空串；正常只读态由 WorldProfileRuntime.ReadOnlyHintZh 供给）。</summary>
        public const string ReadOnlyRefusalFallbackHintZh = "世界档案处于只读保护状态";

        /// <summary>
        /// 只读拒绝回显单源：前缀 + 只读人话（调用方传 WorldProfileRuntime.ReadOnlyHintZh，命令体禁另造原因串）+ 尾注。
        /// </summary>
        public static string FormatReadOnlyRefusalZh(string hintZh)
        {
            string hint = string.IsNullOrEmpty(hintZh) ? ReadOnlyRefusalFallbackHintZh : hintZh;
            return ReadOnlyRefusalPrefix + hint + ReadOnlyRefusalSuffixZh;
        }

        /// <summary>
        /// C3 覆盖清单：已加只读首行门的写魂管理命令（本批 = WorldDataCommandNames 19 条全集，顺序同表）。
        /// 增删/改名必须同批同步本表 + ConsoleCommands.cs 各命令体首行门 + 源码锁测试。
        /// </summary>
        public static readonly string[] ReadOnlyGatedCommandNames =
        {
            "dd_xp", "dd_absorb", "dd_awaken", "dd_reroll", "dd_mastery",
            "dd_tune", "dd_absorbring", "dd_moveskill", "dd_spiritfull", "dd_learnbyname",
            "dd_clearcd", "dd_setspirit", "dd_setsoul", "dd_clearsoul", "dd_learnskill",
            "dd_clearskills", "dd_w16test", "dd_w16ally", "dd_trimrings"
        };

        /// <summary>是否已加只读首行门（Ordinal 精确匹配）。</summary>
        public static bool IsReadOnlyGatedCommand(string commandName)
        {
            if (string.IsNullOrEmpty(commandName)) return false;
            for (int i = 0; i < ReadOnlyGatedCommandNames.Length; i++)
            {
                if (string.Equals(ReadOnlyGatedCommandNames[i], commandName, StringComparison.Ordinal)) return true;
            }
            return false;
        }
    }
}
