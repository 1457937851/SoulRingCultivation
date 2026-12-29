using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 需求 truebody-v1 T3a（C5 + C2）宿主接线源码锁（含 R1 补正轮新增的 R1-1 / R1-2 / R1-3 锁）。
    /// 判定本身在 Core（TrueBodyCastVisualRules，已由 TrueBodyCastVisualRulesTests 覆盖；
    /// 账本节流/处置在 TrueBodyVisualLedgerRules，已由 TrueBodyVisualLedgerRulesTests 覆盖），
    /// 本类只锁「宿主真的按 Core 的判定执行了，而且没有偷偷退回 4Hz 拍子 / 局施法锁窗 / Ex 包路径 / 无抑制窗的触发」。
    /// </summary>
    public sealed class TrueBodyT3aWiringLockTests
    {
        private const string Coop = "src/CoopSyncManager.cs";
        private const string Input = "src/TrueBodyInput.cs";
        private const string Morph = "src/BeastMorph.cs";
        private const string Anim = "src/BeastTrueFormAnim.cs";
        private const string CoreRules = "src/Core/TrueBodyCastVisualRules.cs";
        private const string ZdoCodec = "src/Core/PlayerVisualZdoCodec.cs";
        private const string Buffs = "src/DdBuffs.cs";

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Read(string rel)
        {
            return SourceLockKit.StripComments(File.ReadAllText(Path.Combine(RepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar))))
                .Replace("\r\n", "\n");
        }

        private static string MethodBody(string rel, string signature)
        {
            return SourceLockKit.ExtractMethodBody(Read(rel), signature);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        // ============================================================================================
        // C5：远端玩家真身期换武器不露浮空武器（10Hz，独立于 4Hz 镜像拍子）
        // ============================================================================================

        [Fact]
        public void C5_RemoteLedgerRefresh_RunsAt10HzBeforeFourHzGate()
        {
            string tick = MethodBody(Coop, "public static void TickVisualMirror(Player localPlayer, SoulState localSoul)");
            Assert.NotEmpty(tick);

            string hook = "TrueBodyVisualLedgerRules.ShouldScan(Time.time, s_remoteLedgerScanAt, TrueBodyVisualLedgerRules.ScanIntervalSeconds)";
            int hookAt = tick.IndexOf(hook, StringComparison.Ordinal);
            // 挂在 4Hz 镜像拍子上会留 0.25s 浮空窗口（需求 C5 明写），所以闸门必须排在 0.25s 早退之前
            int gateAt = tick.IndexOf("if (Time.time < s_nextVisualSyncAt) return;", StringComparison.Ordinal);

            Assert.True(hookAt > 0, "TickVisualMirror 缺失 C5 的 10Hz 账本刷新闸门");
            Assert.True(gateAt > 0, "TickVisualMirror 缺失既有 0.25s 镜像拍子闸门");
            Assert.True(hookAt < gateAt, "C5 闸门必须排在 0.25s 镜像拍子早退之前（否则 10Hz 名不副实）");
            // 秒数只能来自 Core 单源，宿主禁写 0.1f 字面量
            Assert.DoesNotContain("0.1f", tick);

            Assert.Contains("s_remoteLedgerScanAt = Time.time;", tick);
            Assert.Equal(1, CountOf(tick, "RefreshRemoteHiddenVisuals(localPlayer);"));
            // 记时必须在调用之前（先记后做，异常时最多漏一次而不是每帧重试）
            Assert.True(tick.IndexOf("s_remoteLedgerScanAt = Time.time;", StringComparison.Ordinal)
                        < tick.IndexOf("RefreshRemoteHiddenVisuals(localPlayer);", StringComparison.Ordinal));
        }

        [Fact]
        public void C5_RemoteLedgerRefresh_HitsEveryRemotePlayerExactlyOnce()
        {
            string body = MethodBody(Coop, "private static void RefreshRemoteHiddenVisuals(Player localPlayer)");
            Assert.NotEmpty(body);

            // 唯一执行点 = BeastMorph.RefreshHiddenVisuals（不改其内部判定，纯新增调用）
            Assert.Equal(1, CountOf(body, "BeastMorph.RefreshHiddenVisuals(p)"));
            // 本地玩家走 SkillSystem.TickTrueBody 那条 10Hz 路，这里必须跳过（否则同一人一拍扫两次）
            Assert.Contains("p == localPlayer", body);
            // 遍历全部在场景玩家（远端 = 非本地）
            Assert.Contains("Player.GetAllPlayers()", body);
            // Gate b：新增 catch 体内必须有直接的 LogWarning
            Assert.Contains("DouluoPlugin.Log.LogWarning(", body);
        }

        [Fact]
        public void C5_RefreshHiddenVisuals_InternalsUntouchedByThisUnit()
        {
            string refresh = MethodBody(Morph, "public static int RefreshHiddenVisuals(Player p)");
            Assert.NotEmpty(refresh);
            // T1 的成果：只追加/重关，绝不点亮；本单不改它（纯新增调用）
            Assert.DoesNotContain("enabled = true", refresh);
            Assert.DoesNotContain("s_hidden.Remove", refresh);
            // O(1) 早退（账本无键）必须在 try/正文之前，这是「非真身远端玩家零开销」的代码级依据
            int earlyReturn = refresh.IndexOf("if (!s_hidden.TryGetValue(id, out list)) return 0;", StringComparison.Ordinal);
            Assert.True(earlyReturn > 0, "RefreshHiddenVisuals 的 O(1) 早退被删了？非真身远端玩家会变成全量扫描");
        }

        // ============================================================================================
        // C2 发送端：复用既有 DdSkillCastVisual，严禁 Ex 路径
        // ============================================================================================

        [Fact]
        public void C2_Sender_ReusesLegacyPayloadAndNeverTouchesExPath()
        {
            string send = MethodBody(Coop, "public static void SendTrueBodyCastVisual(Player caster, int slot)");
            Assert.NotEmpty(send);

            // 复用既有 RPC 名与三参载荷；order 用 Core 的负哨兵（R1-2），不得写裸 0
            Assert.Contains("\"DdSkillCastVisual\"", send);
            Assert.Equal(1, CountOf(send, "InvokeRoutedRPC(ZRoutedRpc.Everybody, \"DdSkillCastVisual\""));
            Assert.Contains("TrueBodyCastVisualRules.SentinelOrder", send);
            Assert.DoesNotContain(", 0, slot)", send);
            // 严禁走 Ex 路径 / 已学技解析：真身槽位不在 LearnedSkills 里，撞上会误播别人的 VFX
            Assert.DoesNotContain("SendSkillCastVisualEx", send);
            Assert.DoesNotContain("ResolveCastSkillId", send);
            Assert.DoesNotContain("SendSkillCastVisual(", send);
            // 零新 payload 字段：不构造 ZPackage
            Assert.DoesNotContain("new ZPackage()", send);
            // 守卫口径在 Core（宿主不自写四条布尔判定）
            Assert.Contains("TrueBodyCastVisualRules.ShouldSend(", send);
            // Gate b：新增 catch 体内必须有直接的 LogWarning
            Assert.Contains("DouluoPlugin.Log.LogWarning(", send);
        }

        // ============================================================================================
        // C2 调用点：只在「技能真的发生了」之后发，且槽位 1-6 才发
        // ============================================================================================

        [Fact]
        public void C2_MechanicSite_SendsAfterDoneAndOutsideFailureBranch()
        {
            string mech = MethodBody(Input,
                "private static bool CastMonsterMechanic(Player player, SoulState soul, int key, TrueBodyInputBinding binding)");
            Assert.NotEmpty(mech);

            Assert.Equal(1, CountOf(mech, "SendTrueBodyCastVisual"));
            int sendAt = mech.IndexOf("SendTrueBodyCastVisual", StringComparison.Ordinal);

            int doneCheckAt = mech.IndexOf("if (outcome != BossMechanicDispatchResult.Done)", StringComparison.Ordinal);
            int playAt = mech.IndexOf("TrueFormCastRuntime.Play(player, soul.SoulId, binding.MechanicKey", StringComparison.Ordinal);
            Assert.True(doneCheckAt > 0, "机制位 Done 判定不见了");
            Assert.True(playAt > doneCheckAt, "本地演出必须排在 Done 判定之后");
            Assert.True(sendAt > playAt, "发送点必须紧跟本地演出（同一个成功点）");
            // Armed（陨石选点第一步）与失败分支都在上面 return：发送点绝不能被包进失败块里
            Assert.False(SourceLockKit.IsInsideBracedBlock(mech, doneCheckAt, sendAt), "发送点不得落进失败分支");
        }

        [Fact]
        public void C2_SlotSite_SendsOnlyWhenExecutedAndNeverDoubleSends()
        {
            string atk = MethodBody(Input,
                "private static bool CastMonsterAttack(Player player, SoulState soul, int key, float fixedCd,");
            Assert.NotEmpty(atk);

            Assert.Equal(1, CountOf(atk, "SendTrueBodyCastVisual"));
            int sendAt = atk.IndexOf("SendTrueBodyCastVisual", StringComparison.Ordinal);

            int fallbackAt = atk.IndexOf("TrueFormCastAnimRules.FallbackSecondsForAction", StringComparison.Ordinal);
            Assert.True(fallbackAt > 0);
            Assert.True(sendAt > fallbackAt, "发送点必须紧跟本地演出");

            // 必须包在 `if (executed) { … }` 块内：Execute 没成功 ⇒ 技能没发生 ⇒ 不发（防假反馈）
            int blockOpen = atk.LastIndexOf('{', fallbackAt);
            Assert.True(blockOpen > 0);
            Assert.True(SourceLockKit.IsInsideBracedBlock(atk, blockOpen, sendAt), "发送点必须留在 if (executed) 块内");

            // 机制分支在到达发送点之前就 return 了 ⇒ 一次施放恰一次发送，不会双发
            int mechReturnAt = atk.IndexOf("return CastMonsterMechanic(player, soul, key, binding.Value);", StringComparison.Ordinal);
            Assert.True(mechReturnAt > 0);
            Assert.True(mechReturnAt < blockOpen, "机制分支必须先于槽技发送点返回，否则同一次施放会发两个包");
        }

        [Fact]
        public void C2_ExactlyTwoSendSitesInTrueBodyInput()
        {
            string all = Read(Input);
            // R1-3：宽松匹配（只认标识符，不认参数名/排版）——换参名、换行、拆成多行都绕不过这条锁。
            // 左/右键是第三个潜在成功点，但本单明确不做（无法由 slot 推导）——恰 2 处就是这条边界。
            Assert.Equal(2, CountOf(all, "SendTrueBodyCastVisual"));
            // Tick()（鼠标键）里不得出现发送调用
            string tick = MethodBody(Input, "public static void Tick(Player player, SoulState soul)");
            Assert.DoesNotContain("SendTrueBodyCastVisual", tick);
        }

        // ============================================================================================
        // R1-1：远端克隆体的轮换抑制窗（显式 trigger 与轮换 trigger 不得抢帧）
        // ============================================================================================

        [Fact]
        public void R1_1_RemoteCastTriggerOpensSuppressionWindowAtomically()
        {
            string entry = MethodBody(Anim, "public static bool TriggerForRemoteCast(Player source, string name)");
            Assert.NotEmpty(entry);
            // 打动作与开窗必须在**同一个**入口里成对（拆成两次公开调用就会有「打了没抑制」的漏写面）
            Assert.Contains("driver.TryPlayCastTrigger(name)", entry);
            Assert.Contains("driver.SuppressRotation(TrueFormCastAnimRules.RotationSuppressSeconds)", entry);
            Assert.True(entry.IndexOf("TryPlayCastTrigger", StringComparison.Ordinal)
                        < entry.IndexOf("SuppressRotation", StringComparison.Ordinal), "先打中才算施法发生，再开窗");

            // 消费端只能走这个入口，绝不自己拼两句话
            string rpc = MethodBody(Coop, "private static void RPC_SkillCastVisual(long sender, ZDOID casterId, int order, int slot)");
            Assert.Equal(1, CountOf(rpc, "DdTrueFormAnimDriver.TriggerForRemoteCast(caster, triggers[i])"));
            Assert.DoesNotContain("TriggerForSource(", rpc);
            Assert.DoesNotContain(".SuppressRotation(", rpc);
        }

        [Fact]
        public void R1_1_DriverRotationGateHasSingleEntryForLocalAndRemote()
        {
            string gate = MethodBody(Anim, "private bool RotationSuppressed()");
            Assert.NotEmpty(gate);
            // 本地/远端在同一处分流：本地仍走 TrueFormCastRuntime 单源，远端查本实例窗
            Assert.Contains("TrueFormCastRuntime.SuppressesRotation(Source)", gate);
            Assert.Contains("Source == Player.m_localPlayer", gate);
            Assert.Contains("Time.time < _externalRotationSuppressUntil", gate);

            // Update 里的轮换闸只剩一个入口，且不再直接问 TrueFormCastRuntime（否则远端恒 false 的老 bug 复活）；
            // B3（K3/L-16 同步）：轮换闸保留 !RotationSuppressed()，并加模板魂（AppliesTo）停用守卫（BA5 起 Boss 也停）。
            string update = MethodBody(Anim, "private void Update()");
            Assert.Contains("&& !RotationSuppressed()", update);
            Assert.Contains("&& !MonsterAttackTemplateRules.AppliesTo(SoulId)", update);
            Assert.DoesNotContain("TrueFormCastRuntime", update);

            // 窗口本体是实例字段（克隆体销毁即消失，没有需要回清的静态表）
            string field = Read(Anim);
            Assert.Contains("private float _externalRotationSuppressUntil;", field);
            string onDestroy = MethodBody(Anim, "private void OnDestroy()");
            Assert.Contains("_externalRotationSuppressUntil = 0f;", onDestroy);
            // 秒数禁魔数：开窗只接受 Core 单源常量（调用点在 TriggerForRemoteCast，已在上一方法锁定）
            Assert.DoesNotContain("SuppressRotation(0.", field);
            Assert.DoesNotContain("SuppressRotation(1.", field);
        }

        // ============================================================================================
        // R2-5：远端抑制窗跟随实测动画长度（而非固定 1.5s）
        // ============================================================================================

        [Fact]
        public void R2_5_RemoteSuppressionRefinesFromMeasuredLength()
        {
            string measure = MethodBody(Anim, "private void UpdateCastLockMeasurement()");
            Assert.NotEmpty(measure);

            // 分流：本地仍交本地状态机（唯一真源），远端自己收紧
            Assert.Contains("if (Source != null && Source == Player.m_localPlayer)", measure);
            Assert.Equal(1, CountOf(measure, "TrueFormCastRuntime.OnAnimLengthMeasured(Source, length, animatorSpeed);"));
            int localAt = measure.IndexOf("TrueFormCastRuntime.OnAnimLengthMeasured", StringComparison.Ordinal);
            int remoteAt = measure.IndexOf("_externalRotationSuppressUntil = ", StringComparison.Ordinal);
            Assert.True(remoteAt > localAt, "远端收紧必须是本地回传之后的另一条分支（不能抢本地锁窗）");

            // 窗长只引用 Core 单源，且从施法时刻起算（不白送读长度那一两帧）
            Assert.Contains("TrueFormCastAnimRules.ResolveRotationSuppressSeconds(length)", measure);
            Assert.Contains("_externalCastStartedAt", measure);
            Assert.DoesNotContain("1.5f", measure); // 禁把 MaxLockSeconds 的数值抄成字面量
            // 防御式早退：没有已开的远端窗就不凭空造窗
            Assert.Contains("if (_externalRotationSuppressUntil <= 0f) return;", measure);

            // 起算时刻在 SuppressRotation 里落账（一处写、一处读）
            string suppress = MethodBody(Anim, "public void SuppressRotation(float seconds)");
            Assert.Contains("_externalCastStartedAt = Time.time;", suppress);
        }

        // ============================================================================================
        // R1-2：真身直发包 vs 普通施法包的判别（负哨兵 order）
        // ============================================================================================

        [Fact]
        public void R1_2_ConsumerDiscriminatesBySentinelBeforeMorphMode()
        {
            string rpc = MethodBody(Coop, "private static void RPC_SkillCastVisual(long sender, ZDOID casterId, int order, int slot)");
            Assert.NotEmpty(rpc);

            // 判据单源在 Core：消费端只调 IsTrueBodyCastPacket，禁写裸比较
            Assert.Contains("bool isTrueBodyCast = TrueBodyCastVisualRules.IsTrueBodyCastPacket(order);", rpc);
            Assert.DoesNotContain("order == 0", rpc);
            Assert.DoesNotContain("order >= 0", rpc);

            // 判别必须在形态位判定**之前**（形态位是子判别，不是主判别）
            int discriminantAt = rpc.IndexOf("IsTrueBodyCastPacket(order)", StringComparison.Ordinal);
            int morphAt = rpc.IndexOf("state.MorphMode >= 2", StringComparison.Ordinal);
            Assert.True(discriminantAt > 0 && morphAt > discriminantAt, "哨兵判别必须排在 MorphMode 之前");
            // 且必须在分支条件里真的用上了（不是算完扔掉）
            Assert.Contains("if (isTrueBodyCast && state != null && state.MorphMode >= 2)", rpc);
            // 自收守卫仍最前
            Assert.True(rpc.IndexOf("caster == Player.m_localPlayer", StringComparison.Ordinal) < discriminantAt);
        }

        // ============================================================================================
        // C2 消费端：魂环浮起保留、绝不使用本地施法锁窗状态机
        // ============================================================================================

        [Fact]
        public void C2_Consumer_KeepsRingFloatAndNeverUsesLocalCastLockStateMachine()
        {
            string rpc = MethodBody(Coop, "private static void RPC_SkillCastVisual(long sender, ZDOID casterId, int order, int slot)");
            Assert.NotEmpty(rpc);

            Assert.Contains("TrueBodyCastVisualRules.TriggersForSlot(state.SoulId, slot)", rpc);
            // 合法静默路径要有 debug 级原因（不是错误、也不是无声吞掉）
            Assert.Contains("TrueBodyCastVisualRules.ExplainMissing(state.SoulId, slot)", rpc);
            Assert.Contains("DouluoPlugin.Log.LogDebug(", rpc);

            // 既有魂环浮起必须保留（需求接受的副作用），且排在真身分支之前（无条件执行）
            int ringAt = rpc.IndexOf("SpiritRingFloat.OnRemoteSkillCast(caster, order, slot", StringComparison.Ordinal);
            int branchAt = rpc.IndexOf("if (isTrueBodyCast && state != null", StringComparison.Ordinal);
            Assert.True(ringAt > 0, "魂环浮起被删了？那是本 RPC 的既有语义");
            Assert.True(ringAt < branchAt);

            // TrueFormCastRuntime 是「本地单施法者」的锁窗状态机（记 s_caster 引用 + 动作锁）：
            // 远端克隆体走它会把队友的招锁住本机玩家。
            Assert.DoesNotContain("TrueFormCastRuntime", rpc);
        }

        // ============================================================================================
        // 红线：零新 RPC 注册、零新 ZDO 键、零新 payload 字段
        // ============================================================================================

        /// <summary>
        /// `dd_` 前缀字符串字面量的全量白名单（**19 个**）。
        /// **清点范围 = 3 个 dd_ 密集文件**（CoopSyncManager / PlayerVisualZdoCodec / DdBuffs），不是全仓：
        /// 这三个文件是该批键的**全部读写点**（R2-4 把 DdBuffs 的读端一并纳入，否则在第三个文件加键就能绕过本锁）。
        /// 分组：10 个玩家视觉镜像键 + 6 个队伍减益键 + 3 个非 ZDO 名称（本地化键 dd_slow_name / dd_speed_name，
        /// 环物件名前缀 dd_orbit_ring_，一并冻结防借道）。
        /// 数错了就是红：将来任何人在这三个文件里加一个 dd_ 键都必须同时来改这张表（= 显式换包决定）。
        /// 2026-12-17 A01 方案 A（尘拍板）：显式放行第 10 个镜像键 dd_vis_fly（真身飞行状态位，追加末尾）。
        /// 白名单表 18→19 是「按预留口子同步」的显式换包决定，不是放宽：逐键全等 + 数量相等 + 反向缺键检查全部保留。
        /// </summary>
        private static readonly string[] KnownDdLiterals =
        {
            "dd_vis_hp", "dd_vis_on", "dd_vis_sid", "dd_vis_morph", "dd_vis_rings",
            "dd_vis_scale", "dd_vis_tint", "dd_vis_snd", "dd_vis_pose", "dd_vis_fly",
            "dd_debuff_vuln", "dd_debuff_vuln_until",
            "dd_debuff_break", "dd_debuff_break_until",
            "dd_debuff_root", "dd_debuff_root_until",
            "dd_slow_name", "dd_speed_name", "dd_orbit_ring_"
        };

        /// <summary>把文本里所有 `"dd_…"` 字面量抽出来（去重，保持发现顺序）。</summary>
        private static List<string> ExtractDdLiterals(string text)
        {
            var found = new List<string>();
            const string prefix = "\"dd_";
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(prefix, at, StringComparison.Ordinal);
                if (hit < 0) return found;
                int end = text.IndexOf('"', hit + 1);
                Assert.True(end > hit, "dd_ 字面量未闭合，源码读取面异常");
                string token = text.Substring(hit + 1, end - hit - 1);
                if (!found.Contains(token)) found.Add(token);
                at = end + 1;
            }
        }

        /// <summary>把一批 dd_ 字面量并入集合（跨文件去重）。</summary>
        private static void AddDistinct(List<string> target, List<string> source)
        {
            for (int i = 0; i < source.Count; i++)
            {
                if (!target.Contains(source[i])) target.Add(source[i]);
            }
        }

        [Fact]
        public void ZeroNewZdoKeys_FullInventoryOverThreeFilesMatchesFrozenWhitelist()
        {
            // 清点范围 = 3 个 dd_ 密集文件（不是全仓，见 KnownDdLiterals 的注释）。
            // 跳文件去重：同一批 dd_debuff_* 键在 CoopSyncManager（写端）与 DdBuffs（读端）都会出现，
            // 去重后才是「键集合」口径（否则同一键计数两次，白名单永远对不上）。
            var actual = new List<string>();
            AddDistinct(actual, ExtractDdLiterals(Read(Coop)));
            AddDistinct(actual, ExtractDdLiterals(Read(ZdoCodec)));
            AddDistinct(actual, ExtractDdLiterals(Read(Buffs)));

            var unexpected = new List<string>();
            for (int i = 0; i < actual.Count; i++)
            {
                if (Array.IndexOf(KnownDdLiterals, actual[i]) < 0) unexpected.Add(actual[i]);
            }
            Assert.True(unexpected.Count == 0, "发现白名单外的 dd_ 键（= 换包边界！）：" + string.Join(",", unexpected.ToArray()));

            // 反向也锁：白名单里的每个键都必须在场（防有人删键后测试仍然绿）
            var missing = new List<string>();
            for (int i = 0; i < KnownDdLiterals.Length; i++)
            {
                if (!actual.Contains(KnownDdLiterals[i])) missing.Add(KnownDdLiterals[i]);
            }
            Assert.True(missing.Count == 0, "白名单里的键在源码中消失了：" + string.Join(",", missing.ToArray()));

            Assert.Equal(KnownDdLiterals.Length, actual.Count);
        }

        [Fact]
        public void ZeroNewRpcRegistration_TotalCountIsFrozen()
        {
            string coop = Read(Coop);
            // 冻结既有注册总数：任何新增 RPC（泛型或字符串重载）都会红
            // 2026-12-15（缺陷 2）：显式放行 1 条新 RPC 注册（DdTrueFormAttackAnim，真身模板招远端动作名），
            // 27→28 / 26→27；除这张表外任何新增注册仍会红。
            // 2026-12-17（A06-b 服主远程管理阶段2，尘拍板）：显式放行第 29 条 RPC（DdAdminRemoteOp，
            // 房主↔目标管理指令/回执/远程快照；新 RPC=换包边界，发布链统管 bump），28→29 / 27→28；
            // 按预留口子同步：计数仍硬冻结，除显式放行外任何新增注册仍会红（非放宽）。
            // 按预留口子同步（2026-12-19）：33→34 / 32→33 —— 新增 DdDamageNumberTint（伤害数字分色·多人全端同步，1.2.1 发布链统一 bump）。
            // 按预留口子同步（2026-12-20）：34→37 / 33→36 —— 新增 DdSlowEnemy / DdStunEnemy / DdStaggerEnemy（联机同步修复批 G-5/G-1，换包边界）。
            // 联机表现 C · Wave 2 新拍板：新增 DdSkillFxEvent（1 条 ZPackage RPC），注册数 37 → 38。
            // 联机表现 C · Wave 2 新拍板：新增 DdSkillFxEvent（1 条 ZPackage RPC），注册数 37 → 38 / 泛型 36 → 37。
            Assert.Equal(39, CountOf(coop, "ZRoutedRpc.instance.Register"));
            Assert.Equal(38, CountOf(coop, "Register<"));
            // 本单没有为真身施法新开 C2 的 DdTrueBodyCastVisual 名（缺陷 2 走独立新名 DdTrueFormAttackAnim）
            Assert.DoesNotContain("DdTrueBodyCastVisual", coop);

            // 新 Core 文件是纯判定：不碰 ZDO、不碰任何 dd_* 键、不注册 RPC、不构 payload
            string core = SourceLockKit.StripComments(
                File.ReadAllText(Path.Combine(RepoRoot(), CoreRules.Replace('/', Path.DirectorySeparatorChar))));
            Assert.DoesNotContain("\"dd_", core);
            Assert.DoesNotContain("ZDO", core);
            Assert.DoesNotContain("Register<", core);
            Assert.DoesNotContain("new ZPackage()", core);
        }

        [Fact]
        public void CoreRulesFile_IsZeroUnity()
        {
            string core = SourceLockKit.StripComments(
                File.ReadAllText(Path.Combine(RepoRoot(), CoreRules.Replace('/', Path.DirectorySeparatorChar))));
            // Core 零 Unity 依赖（tests 只引用 Core，编译期也会挡；这里给源码级红字）
            Assert.DoesNotContain("UnityEngine", core);
            Assert.DoesNotContain("using Unity", core);
        }
    }
}
