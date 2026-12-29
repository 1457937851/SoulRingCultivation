using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// m15 片 2：真身施法演出协调的**生产接线**源码锁。
    ///
    /// <para>
    /// 宿主程序集（<c>src/</c> 里的非 Core 文件）引用 Unity/BepInEx，测试项目只引用 Core，故宿主侧行为只能读源码锁
    /// ——仓库既有范式（<c>S04IceBlockerRoarWiringLockTests</c> / <c>ElderRealUnitWiringLockTests</c>）。
    /// 每条锁先 <see cref="SourceLockKit.StripComments"/> 再匹配（注释里同名串会让锁假绿），并配「变异真红」：
    /// 判据抽成纯谓词，正本 <c>Assert.True</c>、变异本 <c>Assert.False</c>，且先自证变异真的发生。
    /// </para>
    ///
    /// 锁面（对应尘四裁决 + 摸底 §5）：
    /// <list type="number">
    /// <item><b>接线两处</b>：左/右键（CastMonsterAttack）与机制位（CastMonsterMechanic）各调一次
    ///   <c>TrueFormCastRuntime.Play</c>，且都在「成功」判定之后（技能没发生就不播）。</item>
    /// <item><b>机制位顺序</b>：Play 必须在 <c>outcome != Done</c> 早退之后（Armed 选点态不许放招）。</item>
    /// <item><b>键位回落值单源</b>：宿主只用 Core 的 <c>FallbackSecondsForAction</c> / 档位常量，禁写秒数字面量。</item>
    /// <item><b>Reset 清点</b>：<c>TrueBodyInput.Reset</c> 真的清锁窗（死亡/切魂/退世界同一清点）。</item>
    /// <item><b>按来源过滤</b>：<c>DriverForSource</c> 真遍历 <c>s_active</c> 并 <c>ReferenceEquals(d.Source, source)</c>，
    ///   <c>TriggerForSource</c> 走它而**不是** <c>TriggerAllActive</c>（后者是全局首个命中，联机会打到别人的克隆）。</item>
    /// <item><b>读长度口径</b>：测量在 trigger 打完的**下一帧**做，过渡期读 next 状态（不拿待机循环长度冒充攻击长度）。</item>
    /// <item><b>轮换抑制</b>：<c>Update</c> 的轮换分支受统一入口 <c>RotationSuppressed()</c> 闸住（防同帧双打）；
    ///   本地走 <c>TrueFormCastRuntime</c> 单源，远端走驱动自持的 per-克隆体窗（T3a R1-1）。</item>
    /// <item><b>宿主零 trigger 字面量</b>：三个宿主文件不许出现任何 Boss trigger 名（真源只在 Core 表）。</item>
    /// <item><b>探针</b>：<c>GetSummaryLine</c> 带 <c>castanim= / castlen= / castlock= / castsrc=</c>（dd_trueanim 直接打印）。</item>
    /// </list>
    /// </summary>
    public sealed class TrueFormCastAnimWiringLockTests
    {
        private const string CastMonsterAttackSignature =
            "private static bool CastMonsterAttack(Player player, SoulState soul, int key, float fixedCd,";
        private const string CastMonsterMechanicSignature =
            "private static bool CastMonsterMechanic(Player player, SoulState soul, int key, TrueBodyInputBinding binding)";
        private const string TrueBodyResetSignature = "public static void Reset()";
        private const string TickSignature = "public static void Tick(Player player, SoulState soul)";
        private const string UpdateSignature = "private void Update()";
        private const string UpdateMeasureSignature = "private void UpdateCastLockMeasurement()";
        private const string DriverForSourceSignature = "public static DdTrueFormAnimDriver DriverForSource(Player source)";
        private const string TriggerForSourceSignature = "public static bool TriggerForSource(Player source, string name)";
        private const string TryPlayCastTriggerSignature = "public bool TryPlayCastTrigger(string name)";
        private const string PlaySignature = "public static void Play(Player player, string soulId, string key, float fallbackSeconds)";
        private const string MeasuredSignature = "public static void OnAnimLengthMeasured(Player source, float measuredSeconds, float animatorSpeed)";
        private const string IsLockingSignature = "public static bool IsLocking(Player player)";
        private const string GetSummaryLineSignature = "public string GetSummaryLine()";
        private const string RuntimeResetSignature = "public static void Reset()";

        // ============================================================================================
        // 源码读取（单源助手）
        // ============================================================================================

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

        private static string Code(string raw)
        {
            return SourceLockKit.StripComments(raw);
        }

        private static string Body(string raw, string signature)
        {
            return SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(raw, signature));
        }

        private static string TrueBodyInputRaw() { return ReadSource("src", "TrueBodyInput.cs"); }
        private static string BeastAnimRaw() { return ReadSource("src", "BeastTrueFormAnim.cs"); }
        private static string CastRuntimeRaw() { return ReadSource("src", "TrueFormCastRuntime.cs"); }

        private static int CountOf(string haystack, string needle)
        {
            int count = 0;
            int i = 0;
            while (true)
            {
                int at = haystack.IndexOf(needle, i, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                i = at + needle.Length;
            }
        }

        // ============================================================================================
        // 判据（谓词）：正本与变异本共用
        // ============================================================================================

        /// <summary>① 接线两处：左/右键在 executed 之后播，机制位在 Done 之后播。</summary>
        private static bool TwoWiringPointsInvariant(string attackBody, string mechanicBody)
        {
            int executedGuard = attackBody.IndexOf("if (executed)", StringComparison.Ordinal);
            int attackPlay = attackBody.IndexOf(
                "TrueFormCastRuntime.Play(player, soul.SoulId, binding.Value.SkillId,", StringComparison.Ordinal);
            int doneGate = mechanicBody.IndexOf("if (outcome != BossMechanicDispatchResult.Done)", StringComparison.Ordinal);
            int mechanicPlay = mechanicBody.IndexOf(
                "TrueFormCastRuntime.Play(player, soul.SoulId, binding.MechanicKey,", StringComparison.Ordinal);
            // 每个成功点只允许一次 Play 调用（禁「一处接两遍」式双打）
            return executedGuard >= 0 && attackPlay > executedGuard
                && doneGate >= 0 && mechanicPlay > doneGate
                && CountOf(attackBody, "TrueFormCastRuntime.Play(") == 1
                && CountOf(mechanicBody, "TrueFormCastRuntime.Play(") == 1;
        }

        /// <summary>② 回落值单源：宿主只用 Core 档位，不写锁窗秒数字面量。</summary>
        private static bool FallbackSingleSourceInvariant(string attackBody, string mechanicBody, string tickBody)
        {
            bool callsCore = attackBody.Contains("TrueFormCastAnimRules.FallbackSecondsForAction(")
                && mechanicBody.Contains("TrueFormCastAnimRules.MechanicFallbackSeconds");
            bool noLiterals = !attackBody.Contains("0.45f") && !attackBody.Contains("0.75f")
                && !mechanicBody.Contains("0.9f")
                && !tickBody.Contains("MaxLockSeconds");
            return callsCore && noLiterals;
        }

        /// <summary>③ Reset 清点：TrueBodyInput.Reset 清锁窗。</summary>
        private static bool ResetClearsLockInvariant(string resetBody)
        {
            return resetBody.Contains("s_activeUntil = 0f;")
                && resetBody.Contains("s_cdUntil.Clear();")      // 原有清点不得被顶掉
                && resetBody.Contains("TrueFormCastRuntime.Reset();");
        }

        /// <summary>④ 按来源过滤：DriverForSource 真遍历并引用判等；TriggerForSource 走它、不走 TriggerAllActive。</summary>
        private static bool SourceFilteredInvariant(string beastAnimCode, string driverBody, string triggerBody)
        {
            bool traverses = driverBody.Contains("s_active.Count")
                && driverBody.Contains("ReferenceEquals(d.Source, source)");
            bool delegates = triggerBody.Contains("DriverForSource(source)")
                && triggerBody.Contains("TryPlayCastTrigger(name)")
                && !triggerBody.Contains("TriggerAllActive");
            return traverses && delegates;
        }

        /// <summary>⑤ 读长度口径：下一帧读、过渡期读 next 状态、读完交给运行时。</summary>
        private static bool MeasureInvariant(string measureBody, string updateBody)
        {
            int frameGuard = measureBody.IndexOf("if (frameDelta < 1) return;", StringComparison.Ordinal);
            int transition = measureBody.IndexOf("IsInTransition(0)", StringComparison.Ordinal);
            int nextState = measureBody.IndexOf("GetNextAnimatorStateInfo(0).length", StringComparison.Ordinal);
            int report = measureBody.IndexOf("TrueFormCastRuntime.OnAnimLengthMeasured(Source, length, animatorSpeed)", StringComparison.Ordinal);
            bool scheduled = updateBody.Contains("if (_castMeasureFrame >= 0) UpdateCastLockMeasurement();");
            return frameGuard >= 0 && transition > frameGuard && nextState > transition && report > nextState && scheduled;
        }

        /// <summary>
        /// ⑥ 轮换抑制：轮换分叉必须被**统一判定入口** <c>RotationSuppressed()</c> 闸住，
        /// 且该入口同时覆盖本地（TrueFormCastRuntime 单源）与远端（T3a R1-1：驱动自持的 per-克隆体窗）两条路径。
        /// 驱动侧仍**禁止自造固定秒数**（三审中低-3/中低-4 的 1.5s 死区老写法）：窗长只能引用 Core 的
        /// <c>TrueFormCastAnimRules.RotationSuppressSeconds</c>——禁 <c>_explicitCastUntil</c> 式自算时间戳，
        /// 禁把 <c>MaxLockSeconds</c> 当抑制窗。
        /// </summary>
        private static bool RotationSuppressedInvariant(string updateBody, string beastAnimCode)
        {
            int rotation = updateBody.IndexOf("_anim.SetTrigger(_validAttackTriggers[idx]);", StringComparison.Ordinal);
            int gate = updateBody.IndexOf("!RotationSuppressed()", StringComparison.Ordinal);
            // B3（K3/K9，L-16 同步）：模板魂（AppliesTo）停用上升沿轮播（旧触发源=本体攻击，K9 后失效）；
            // BA5（K-B1）起 Boss 也停（AppliesTo 放开 Boss，字面量保留门自动覆盖）。两条守卫（抑窗 + 模板魂停用）缺一不可。
            int templateGuard = updateBody.IndexOf("!MonsterAttackTemplateRules.AppliesTo(SoulId)", StringComparison.Ordinal);
            bool gateCoversBothPaths = beastAnimCode.Contains("TrueFormCastRuntime.SuppressesRotation(Source)")
                && beastAnimCode.Contains("Time.time < _externalRotationSuppressUntil");
            bool windowLengthIsCoreSingleSource = beastAnimCode.Contains("SuppressRotation(TrueFormCastAnimRules.RotationSuppressSeconds)")
                && !beastAnimCode.Contains("_explicitCastUntil")
                && !beastAnimCode.Contains("TrueFormCastAnimRules.MaxLockSeconds");
            return rotation >= 0 && gate >= 0 && gate < rotation && templateGuard > gate && templateGuard < rotation
                && gateCoversBothPaths && windowLengthIsCoreSingleSource;
        }

        /// <summary>
        /// ⑦ 宿主零 trigger 字面量（真源只在 Core 表）。
        /// 禁词表**从 Core 表动态派生**（表新增 trigger 名自动入锁，不再手抄子集 —— 三审中-1/G7），
        /// 再叠两条「裸名负向项」：`attack` / `attack0` 在六 Boss 上均不存在（实证档案 §三.6），
        /// 宿主若出现它们就等于在自造兜底 trigger。
        /// 唯一豁免：`Animator.StringToHash("attack")`——那是**状态 tag**（驱动判定 Player.InAttack 语义用），
        /// 与 trigger 参数同名不同物，扫描前先把它剔掉（豁免范围最小，不放大到其它调用形态）。
        /// </summary>
        private static string[] DeriveBannedTriggerLiterals()
        {
            var names = new List<string>();
            IReadOnlyList<string> rows = TrueFormCastAnimRules.Rows;
            for (int i = 0; i < rows.Count; i++)
            {
                string[] parts = rows[i].Split('|');
                if (parts.Length != 3) continue;
                string field = parts[2].Trim();
                if (field.Length == 0) continue;
                string[] triggers = field.Split(',');
                for (int t = 0; t < triggers.Length; t++)
                {
                    string literal = "\"" + triggers[t].Trim() + "\"";
                    if (!names.Contains(literal)) names.Add(literal);
                }
            }
            // 裸名负向项：表里没有它们，宿主也不许有（它们是「六 Boss 均不存在」的推导裸名）
            names.Add("\"attack\"");
            names.Add("\"attack0\"");
            return names.ToArray();
        }

        private static bool NoTriggerLiteralInvariant(params string[] hostCodes)
        {
            string[] banned = DeriveBannedTriggerLiterals();
            for (int f = 0; f < hostCodes.Length; f++)
            {
                if (hostCodes[f] == null) return false;
                // 豁免：状态 tag 的 StringToHash("attack")（同名不同物），扫前剔掉
                string code = hostCodes[f].Replace("Animator.StringToHash(\"attack\")", "Animator.StringToHash(<TAG>)");
                for (int i = 0; i < banned.Length; i++)
                {
                    if (code.Contains(banned[i])) return false;
                }
            }
            return true;
        }

        /// <summary>⑧ 探针：摘要行带 castanim / castlen / castlock / castsrc。</summary>
        private static bool ProbeInvariant(string summaryLineBody)
        {
            return summaryLineBody.Contains("\" castanim=\"")
                && summaryLineBody.Contains("\" castlen=\"")
                && summaryLineBody.Contains("\" castlock=\"")
                && summaryLineBody.Contains("\" castsrc=\"");
        }

        /// <summary>⑪ 运行时清点面：施法者引用、锁窗截止、轮换抑制截止、待测量标记都要清。</summary>
        private static bool RuntimeResetInvariant(string body)
        {
            return body.Contains("s_caster = null;")
                && body.Contains("s_lockUntil = 0f;")
                && body.Contains("s_rotationUntil = 0f;")
                && body.Contains("s_pendingMeasure = false;");
        }

        /// <summary>⑩ Tick 的 LMB/RMB 自闸：两个鼠标键落在闸内、悬停留在闸外、槽技不受闸。</summary>
        private static bool TickGateInvariant(string tickBody)
        {
            int gate = tickBody.IndexOf("if (!TrueFormCastRuntime.IsLocking(player))", StringComparison.Ordinal);
            if (gate < 0) return false;
            int open = SourceLockKit.IndexOfCodeBrace(tickBody, gate);
            if (open < 0) return false;
            int close = SourceLockKit.FindMatchingBrace(tickBody, open);
            if (close < open) return false;

            int attack = tickBody.IndexOf("ZInput.GetButtonDown(\"Attack\")", StringComparison.Ordinal);
            int secondary = tickBody.IndexOf("ZInput.GetButtonDown(\"SecondaryAttack\")", StringComparison.Ordinal);
            int hover = tickBody.IndexOf("BossMechanicRuntime.TickFlightHover(player, soul);", StringComparison.Ordinal);

            bool mouseInsideGate = attack > open && attack < close && secondary > open && secondary < close;
            bool hoverOutsideGate = hover > close;                       // 悬停必须在自闸之外（否则锁窗内不悬停 = 真身飞行会掉）
            // 槽 1-6 不受自闸（可继续按、各自 CD 约束；施法动作锁对槽技同样生效，锁来自 CastMonsterAttack）
            bool noSlotGate = !tickBody.Contains("CastMonsterSkill");
            return mouseInsideGate && hoverOutsideGate && noSlotGate;
        }

        /// <summary>
        /// ⑨ 锁窗结算单源：运行时只用 Core 的钳制函数 + 施法时刻起算 + 轮换抑制窗派生自 Core。
        /// 三审中低-5：质量判定与秒数钳制必须同回一次 Core 调用（`out quality`），宿主不得二次判。
        /// </summary>
        private static bool LockMathInvariant(string playBody, string measuredBody, string isLockingBody)
        {
            bool playUsesCore = playBody.Contains("TrueFormCastAnimRules.TriggersFor(soulId, key)")
                && playBody.Contains("TriggerForSource(player, triggers[i])")
                && playBody.Contains("BeginLock(player, triggers[i], fallbackSeconds)");
            bool measuredUsesCore = measuredBody.Contains("TrueFormCastAnimRules.ResolveLockSeconds(measuredSeconds, s_pendingFallbackSeconds, animatorSpeed, out quality)")
                && measuredBody.Contains("s_lockUntil = s_castStartedAt + seconds;")
                && measuredBody.Contains("TrueFormCastAnimRules.ResolveRotationSuppressSeconds(seconds)")
                // 宿主禁自己判「读数可信/超上限」（原先的 sane/`> MaxLockSeconds` 两处本地判据已删）
                && !measuredBody.Contains("IsNaN(measuredSeconds)")
                && !measuredBody.Contains("TrueFormCastAnimRules.MaxLockSeconds");
            bool selfExpiring = isLockingBody.Contains("ReferenceEquals(player, s_caster)")
                && isLockingBody.Contains("Time.time < s_lockUntil");
            return playUsesCore && measuredUsesCore && selfExpiring;
        }

        // ============================================================================================
        // ① 接线两处（最高危：漏一处就等于一半技能没动作）
        // ============================================================================================

        [Fact]
        public void CastChain_WiresBothSuccessPoints()
        {
            string attack = Body(TrueBodyInputRaw(), CastMonsterAttackSignature);
            string mechanic = Body(TrueBodyInputRaw(), CastMonsterMechanicSignature);

            Assert.True(TwoWiringPointsInvariant(attack, mechanic),
                "左/右键必须在 executed 之后、机制位必须在 outcome==Done 之后各调一次 TrueFormCastRuntime.Play"
                + "（技能没发生就不播；Armed 选点态不许放招）");
        }

        [Fact]
        public void CastChain_MechanicPlayBeforeDoneGate_Mutation_IsCaughtByLock()
        {
            string attack = Body(TrueBodyInputRaw(), CastMonsterAttackSignature);
            string mechanic = Body(TrueBodyInputRaw(), CastMonsterMechanicSignature);
            Assert.True(TwoWiringPointsInvariant(attack, mechanic), "正本必须先是绿的");

            // 变异：把机制位的 Play 挪到「outcome != Done 早退」之前（= 选点第一步就放招的姿势）
            const string playLine =
                "TrueFormCastRuntime.Play(player, soul.SoulId, binding.MechanicKey, TrueFormCastAnimRules.MechanicFallbackSeconds);";
            int at = mechanic.IndexOf(playLine, StringComparison.Ordinal);
            Assert.True(at > 0, "正本里必须存在机制位 Play 行");
            string without = mechanic.Remove(at, playLine.Length);
            int gate = without.IndexOf("if (outcome != BossMechanicDispatchResult.Done)", StringComparison.Ordinal);
            Assert.True(gate > 0);
            string mutated = without.Insert(gate, playLine + "\n            ");

            Assert.Contains(playLine, mutated);                                        // 自证变异真的发生
            Assert.True(mutated.IndexOf(playLine, StringComparison.Ordinal) <= gate, "自证变异真的发生（Play 已挪到早退之前）");
            Assert.False(TwoWiringPointsInvariant(attack, mutated), "机制位 Play 挪到 Done 之前，接线锁必须判红");
        }

        [Fact]
        public void CastChain_MissingAttackWiring_Mutation_IsCaughtByLock()
        {
            string attack = Body(TrueBodyInputRaw(), CastMonsterAttackSignature);
            string mechanic = Body(TrueBodyInputRaw(), CastMonsterMechanicSignature);
            string mutated = attack.Replace(
                "TrueFormCastRuntime.Play(player, soul.SoulId, binding.Value.SkillId,", "TrueFormCastRuntime.PlayForNothing(");

            Assert.DoesNotContain("TrueFormCastRuntime.Play(player, soul.SoulId, binding.Value.SkillId,", mutated);
            Assert.False(TwoWiringPointsInvariant(mutated, mechanic), "左/右键接线被删后，接线锁必须判红");
        }

        [Fact]
        public void CastChain_FallbackSecondsComeFromCore_NoLiterals()
        {
            string attack = Body(TrueBodyInputRaw(), CastMonsterAttackSignature);
            string mechanic = Body(TrueBodyInputRaw(), CastMonsterMechanicSignature);
            string tick = Body(TrueBodyInputRaw(), TickSignature);

            Assert.True(FallbackSingleSourceInvariant(attack, mechanic, tick),
                "锁窗回落值必须取自 Core（FallbackSecondsForAction / MechanicFallbackSeconds），宿主禁写 0.45f/0.75f/0.9f");
        }

        [Fact]
        public void CastChain_FallbackLiteralInHost_Mutation_IsCaughtByLock()
        {
            string attack = Body(TrueBodyInputRaw(), CastMonsterAttackSignature);
            string mechanic = Body(TrueBodyInputRaw(), CastMonsterMechanicSignature);
            string tick = Body(TrueBodyInputRaw(), TickSignature);
            string mutatedAttack = attack.Replace("TrueFormCastAnimRules.FallbackSecondsForAction(key == LeftKey, key == HeavyKey)", "0.45f");

            Assert.Contains("0.45f", mutatedAttack);                                   // 自证变异真的发生
            Assert.False(FallbackSingleSourceInvariant(mutatedAttack, mechanic, tick), "宿主写死 0.45f 后单源锁必须判红");
        }

        // ============================================================================================
        // ② Reset 清点（防卡死第二重）
        // ============================================================================================

        [Fact]
        public void TrueBodyReset_ClearsCastLock()
        {
            string reset = Body(TrueBodyInputRaw(), TrueBodyResetSignature);
            Assert.True(ResetClearsLockInvariant(reset),
                "TrueBodyInput.Reset 必须调 TrueFormCastRuntime.Reset（死亡/切魂/退世界/到期共用这一条清点）");
        }

        [Fact]
        public void TrueBodyReset_MissingLockClear_Mutation_IsCaughtByLock()
        {
            string reset = Body(TrueBodyInputRaw(), TrueBodyResetSignature);
            string mutated = reset.Replace("TrueFormCastRuntime.Reset();", "// removed");

            Assert.DoesNotContain("TrueFormCastRuntime.Reset();", mutated);            // 自证变异真的发生
            Assert.False(ResetClearsLockInvariant(mutated), "删掉 Reset 清点后，清点锁必须判红");
        }

        // ============================================================================================
        // ③ 按来源过滤（联机不误伤别人的克隆体）
        // ============================================================================================

        [Fact]
        public void TriggerForSource_TraversesByReference_NotGlobalFirstHit()
        {
            string beastAnim = Code(BeastAnimRaw());
            string driver = Body(BeastAnimRaw(), DriverForSourceSignature);
            string trigger = Body(BeastAnimRaw(), TriggerForSourceSignature);

            Assert.True(SourceFilteredInvariant(beastAnim, driver, trigger),
                "TriggerForSource 必须按 Source 引用过滤（DriverForSource 遍历 s_active），不得复用 TriggerAllActive 的全局首个命中");
        }

        [Fact]
        public void TriggerForSource_GlobalFirstHit_Mutation_IsCaughtByLock()
        {
            string beastAnim = Code(BeastAnimRaw());
            string driver = Body(BeastAnimRaw(), DriverForSourceSignature);
            string trigger = Body(BeastAnimRaw(), TriggerForSourceSignature);
            string mutated = trigger.Replace("DriverForSource(source)", "TriggerAllActive(name)");

            Assert.Contains("TriggerAllActive(name)", mutated);                        // 自证变异真的发生
            Assert.False(SourceFilteredInvariant(beastAnim, driver, mutated),
                "改成全局首个命中后，来源过滤锁必须判红");
        }

        // ============================================================================================
        // ④ 读长度口径（Q2=B：运行时动画长度）
        // ============================================================================================

        [Fact]
        public void CastLength_ReadOnNextFrame_AndTransitionUsesNextState()
        {
            string update = Body(BeastAnimRaw(), UpdateSignature);
            string measure = Body(BeastAnimRaw(), UpdateMeasureSignature);

            Assert.True(MeasureInvariant(measure, update),
                "动画长度必须在 trigger 打完的下一帧读，过渡期读 next 状态长度，读完一次性交给 TrueFormCastRuntime");
        }

        [Fact]
        public void CastLength_ReadingCurrentStateDuringTransition_Mutation_IsCaughtByLock()
        {
            string update = Body(BeastAnimRaw(), UpdateSignature);
            string measure = Body(BeastAnimRaw(), UpdateMeasureSignature);
            // B23fix-v2（口径卡 §51 修缺陷 B）：测量改成「有界重试到攻击态 settle＋身份判据」后，读 next 长度那句
            // 是 ReadNext 分支里的赋值（不再是三元表达式的另一支）；变异＝把它改成读 current.length（过渡期拿旧动作长度冒充攻击长度）
            string mutated = measure.Replace(
                "if (settle == TrueFormCastMeasureRules.MeasureSettleReadNext) length = _anim.GetNextAnimatorStateInfo(0).length;",
                "if (settle == TrueFormCastMeasureRules.MeasureSettleReadNext) length = current.length;");

            Assert.DoesNotContain("GetNextAnimatorStateInfo(0).length", mutated);      // 自证变异真的发生
            Assert.False(MeasureInvariant(mutated, update),
                "过渡期改读当前状态（= 待机循环长度冒充攻击长度）后，口径锁必须判红");
        }

        [Fact]
        public void CastLength_SameFrameRead_Mutation_IsCaughtByLock()
        {
            string update = Body(BeastAnimRaw(), UpdateSignature);
            string measure = Body(BeastAnimRaw(), UpdateMeasureSignature);
            string mutated = measure.Replace("if (frameDelta < 1) return;", "if (frameDelta < 0) return;");

            Assert.DoesNotContain("if (frameDelta < 1) return;", mutated);             // 自证变异真的发生
            Assert.False(MeasureInvariant(mutated, update), "允许同帧读长度后，下一帧锁必须判红");
        }

        // ============================================================================================
        // ⑤ 轮换抑制（防同帧双打）
        // ============================================================================================

        [Fact]
        public void Rotation_IsSuppressedByRuntimeWindow_FollowingThisCastLock()
        {
            string update = Body(BeastAnimRaw(), UpdateSignature);
            Assert.True(RotationSuppressedInvariant(update, Code(BeastAnimRaw())),
                "轮换分叉必须被 RotationSuppressed() 闸住，且本地/远端两条抑制路径都存在、窗长只引用 Core 单源");
        }

        [Fact]
        public void Rotation_WithoutSuppression_Mutation_IsCaughtByLock()
        {
            string update = Body(BeastAnimRaw(), UpdateSignature);
            string code = Code(BeastAnimRaw());
            Assert.True(RotationSuppressedInvariant(update, code), "正本必须先是绿的");

            string mutated = update.Replace("&& !RotationSuppressed()", "");

            Assert.DoesNotContain("RotationSuppressed()", mutated);              // 自证变异真的发生
            Assert.False(RotationSuppressedInvariant(mutated, code), "去掉抑制窗后，双打锁必须判红");
        }

        [Fact]
        public void Rotation_TemplateBeastGuard_Removal_Mutation_IsCaughtByLock()
        {
            string update = Body(BeastAnimRaw(), UpdateSignature);
            string code = Code(BeastAnimRaw());
            Assert.True(RotationSuppressedInvariant(update, code), "正本必须先是绿的");

            string mutated = update.Replace("&& !MonsterAttackTemplateRules.AppliesTo(SoulId)", "");

            Assert.DoesNotContain("AppliesTo(SoulId)", mutated);              // 自证变异真的发生
            Assert.False(RotationSuppressedInvariant(mutated, code), "去掉模板兽停用轮播守卫后，锁必须判红");
        }

        [Fact]
        public void Rotation_FixedWindowInDriver_Mutation_IsCaughtByLock()
        {
            // 变异：驱动又自己算一个固定抑制窗（= 三审中低-3/中低-4 修掉的老写法：1.5s 死区）
            string update = Body(BeastAnimRaw(), UpdateSignature);
            string code = Code(BeastAnimRaw());
            string mutated = update.Replace("&& !RotationSuppressed()",
                "&& Time.time >= _explicitCastUntil");
            string mutatedCode = code.Replace("private int _castMeasureFrame = -1;",
                "private float _explicitCastUntil;\n        private int _castMeasureFrame = -1;");

            Assert.Contains("_explicitCastUntil", mutatedCode);                        // 自证变异真的发生
            Assert.False(RotationSuppressedInvariant(mutated, mutatedCode),
                "驱动自己记固定抑制窗后，单源锁必须判红");
        }

        [Fact]
        public void TryPlayCastTrigger_SchedulesMeasurement_AndKeepsNoSecondsParam()
        {
            string body = Body(BeastAnimRaw(), TryPlayCastTriggerSignature);
            Assert.Contains("_castMeasureFrame = Time.frameCount;", body);
            Assert.Contains("IsTriggerParam(Animator.StringToHash(name))", body);      // 参数不存在就不打（不硬 SetTrigger）
            // 三审 G1：原先的 fallbackSeconds 是死参 → 已删；驱动不得再碰抑制窗/秒数（长度单源在运行时）
            Assert.DoesNotContain("fallbackSeconds", body);
            Assert.DoesNotContain("_explicitCastUntil", body);
            Assert.DoesNotContain("TrueFormCastAnimRules.MaxLockSeconds", body);
        }

        // ============================================================================================
        // ⑥ 宿主零 trigger 字面量（真源只在 Core 表）
        // ============================================================================================

        [Fact]
        public void HostFiles_ContainNoBossTriggerLiterals()
        {
            Assert.True(NoTriggerLiteralInvariant(Code(BeastAnimRaw()), Code(TrueBodyInputRaw()), Code(CastRuntimeRaw())),
                "Boss trigger 名只许出现在 src/Core/TrueFormCastAnimRules.cs（宿主出现字面量 = 同语义两处各写）");
        }

        [Fact]
        public void BannedList_IsDerivedFromCoreTable_NotAHandCopiedSubset()
        {
            // 三审中-1/G7：原禁词表是手抄 22 条子集（漏 15 个真名，表新增名不会被拦）。
            // 现在从 Core 表动态派生 ⇒ 表里每个 trigger 名都必须在禁词表里，且条数 ≥ 真实名数。
            string[] banned = DeriveBannedTriggerLiterals();
            int measuredNames = 0;
            IReadOnlyList<string> rows = TrueFormCastAnimRules.Rows;
            for (int i = 0; i < rows.Count; i++)
            {
                string[] parts = rows[i].Split('|');
                if (parts.Length != 3) continue;
                string field = parts[2].Trim();
                if (field.Length == 0) continue;
                string[] triggers = field.Split(',');
                for (int t = 0; t < triggers.Length; t++)
                {
                    string literal = "\"" + triggers[t].Trim() + "\"";
                    Assert.Contains(literal, banned);            // 表里每个名字都入锁
                    measuredNames++;
                }
            }
            Assert.True(measuredNames >= 30, "表内 trigger 名数量异常（实测应 ≥30）：" + measuredNames);
            Assert.True(banned.Length >= 32, "禁词表条数应 ≥ 表内名数 + 两条裸名负向项：" + banned.Length);
            // 裸名负向项
            Assert.Contains("\"attack\"", banned);
            Assert.Contains("\"attack0\"", banned);
            // 旧手抄子集漏掉的真实名字（样本抽查：现在必须在）
            Assert.Contains("\"attack2\"", banned);              // S01
            Assert.Contains("\"stomp1\"", banned);               // S02（旧表只抄了 stomp0）
            Assert.Contains("\"punch1\"", banned);               // S03（旧表只抄了 punch0）
            Assert.Contains("\"attack_slash4\"", banned);        // S06（旧表完全漏）
            Assert.Contains("\"attack_Spin\"", banned);          // S07
            Assert.Contains("\"attack_punch_aoe\"", banned);     // S08（m16 对象换 FrozenKing_p3 后的真实名）
        }

        [Fact]
        public void HostFiles_TriggerLiteral_Mutation_IsCaughtByLock()
        {
            string beastAnim = Code(BeastAnimRaw());
            string trueBodyInput = Code(TrueBodyInputRaw());
            string runtime = Code(CastRuntimeRaw());
            // 用旧手抄表漏掉的名字做变异（attack_slash4 不在旧 22 条子集里，证明派生表真的更严）
            string mutated = trueBodyInput.Replace("TrueFormCastAnimRules.MechanicFallbackSeconds",
                "TrueFormCastAnimRules.MechanicFallbackSeconds /* \"attack_slash4\" */");

            Assert.Contains("\"attack_slash4\"", mutated);                            // 自证变异真的发生
            Assert.False(NoTriggerLiteralInvariant(beastAnim, mutated, runtime),
                "宿主写出 trigger 字面量后，单源锁必须判红");
        }

        [Fact]
        public void HostFiles_TagHashExemption_IsNarrow_AndBareAttackLiteralStillBanned()
        {
            // 豁免只限 Animator.StringToHash("attack")（状态 tag，同名不同物）；
            // 其它形态的 "attack" 字面量仍须判红，否则裸名负向项形同不存在。
            string beastAnim = Code(BeastAnimRaw());
            string trueBodyInput = Code(TrueBodyInputRaw());
            string runtime = Code(CastRuntimeRaw());
            Assert.Contains("Animator.StringToHash(\"attack\")", beastAnim);          // 正本里确实有这处豁免
            Assert.True(NoTriggerLiteralInvariant(beastAnim, trueBodyInput, runtime), "豁免后正本必须绿");

            string mutated = trueBodyInput.Replace("TrueFormCastAnimRules.MechanicFallbackSeconds",
                "TrueFormCastAnimRules.MechanicFallbackSeconds /* \"attack\" */");
            Assert.False(NoTriggerLiteralInvariant(beastAnim, mutated, runtime),
                "裸 attack 字面量（非 tag hash 形态）仍须判红");
        }

        // ============================================================================================
        // ⑦ 探针（端内验收抓手）
        // ============================================================================================

        [Fact]
        public void ProbeSummary_ExposesCastAnimAndLock()
        {
            string summary = Body(BeastAnimRaw(), GetSummaryLineSignature);
            Assert.True(ProbeInvariant(summary),
                "dd_trueanim 摘要必须带 castanim= / castlen= / castlock= / castsrc=（端内逐 Boss 验收要靠它读数）");
        }

        [Fact]
        public void ProbeSummary_MissingCastLockField_Mutation_IsCaughtByLock()
        {
            string summary = Body(BeastAnimRaw(), GetSummaryLineSignature);
            string mutated = summary.Replace("\" castlock=\"", "\" lock=\"");

            Assert.Contains("\" lock=\"", mutated);                                   // 自证变异真的发生
            Assert.False(ProbeInvariant(mutated), "改掉 castlock 字段名后，探针锁必须判红");
        }

        // ============================================================================================
        // ⑧ 锁窗结算（时间戳自净 + 长度来自 Core 钳制）
        // ============================================================================================

        [Fact]
        public void LockWindow_UsesCoreClamp_AndSelfExpiresByTimestamp()
        {
            string play = Body(CastRuntimeRaw(), PlaySignature);
            string measured = Body(CastRuntimeRaw(), MeasuredSignature);
            string isLocking = Body(CastRuntimeRaw(), IsLockingSignature);

            Assert.True(LockMathInvariant(play, measured, isLocking),
                "锁窗秒数只能来自 TrueFormCastAnimRules.ResolveLockSeconds，截止从施法时刻起算，IsLocking 按时间戳自净");
        }

        [Fact]
        public void LockWindow_RemovingTimestampGate_Mutation_IsCaughtByLock()
        {
            string play = Body(CastRuntimeRaw(), PlaySignature);
            string measured = Body(CastRuntimeRaw(), MeasuredSignature);
            string isLocking = Body(CastRuntimeRaw(), IsLockingSignature);
            string mutated = isLocking.Replace("return Time.time < s_lockUntil;", "return true;");

            Assert.Contains("return true;", mutated);                                 // 自证变异真的发生
            Assert.False(LockMathInvariant(play, measured, mutated),
                "去掉时间戳自净（= 可能永久锁死）后，锁窗锁必须判红");
        }

        [Fact]
        public void RuntimeReset_ClearsCasterAndTimestamps()
        {
            string body = Body(CastRuntimeRaw(), RuntimeResetSignature);
            Assert.True(RuntimeResetInvariant(body),
                "TrueFormCastRuntime.Reset 必须清施法者引用与截止时间（防跨档/跨玩家残留）");

            string mutated = body.Replace("s_lockUntil = 0f;", "// removed");
            Assert.DoesNotContain("s_lockUntil = 0f;", mutated);       // 自证变异真的发生
            Assert.False(RuntimeResetInvariant(mutated), "删掉截止时间清空后，清点锁必须判红");
        }

        // ============================================================================================
        // ⑨ 锁窗自闸（LMB/RMB 重入）在 TrueBodyInput.Tick，且不误伤槽技与悬停
        // ============================================================================================

        [Fact]
        public void Tick_GatesOnlyMouseButtons_AndKeepsFlightHoverRunning()
        {
            string tick = Body(TrueBodyInputRaw(), TickSignature);
            Assert.True(TickGateInvariant(tick),
                "Tick 必须用 TrueFormCastRuntime.IsLocking 只包住左/右键，悬停（TickFlightHover）留在闸外，槽技不受闸");
        }

        [Fact]
        public void Tick_HoverInsideGate_Mutation_IsCaughtByLock()
        {
            string tick = Body(TrueBodyInputRaw(), TickSignature);
            Assert.True(TickGateInvariant(tick), "正本必须先是绿的");

            // 变异：把悬停调到自闸块内（= 施法锁窗内不悬停，真身飞行会掉）
            const string hover = "BossMechanicRuntime.TickFlightHover(player, soul);";
            int at = tick.IndexOf(hover, StringComparison.Ordinal);
            Assert.True(at > 0);
            string without = tick.Remove(at, hover.Length);
            int gate = without.IndexOf("if (!TrueFormCastRuntime.IsLocking(player))", StringComparison.Ordinal);
            int open = SourceLockKit.IndexOfCodeBrace(without, gate);
            string mutated = without.Insert(open + 1, "\n            " + hover);

            int mutatedGate = mutated.IndexOf("if (!TrueFormCastRuntime.IsLocking(player))", StringComparison.Ordinal);
            int mutatedOpen = SourceLockKit.IndexOfCodeBrace(mutated, mutatedGate);
            int mutatedHover = mutated.IndexOf(hover, StringComparison.Ordinal);
            Assert.True(mutatedHover > mutatedOpen,
                "自证变异真的发生（悬停已挪进自闸块内）");
            Assert.False(TickGateInvariant(mutated), "悬停挪进自闸后，Tick 闸锁必须判红");
        }

        [Fact]
        public void Tick_MouseButtonOutsideGate_Mutation_IsCaughtByLock()
        {
            string tick = Body(TrueBodyInputRaw(), TickSignature);
            const string marker = "if (ZInput.GetButtonDown(\"Attack\"))";
            int at = tick.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(at > 0);
            string without = tick.Remove(at, marker.Length);
            int gate = without.IndexOf("if (!TrueFormCastRuntime.IsLocking(player))", StringComparison.Ordinal);
            string mutated = without.Insert(gate, marker + " { }\n            ");

            Assert.True(mutated.IndexOf(marker, StringComparison.Ordinal) <= gate, "自证变异真的发生（左键已挪到闸外）");
            Assert.False(TickGateInvariant(mutated), "左键自闸被绕过（挪到闸外）后，Tick 闸锁必须判红");
        }
    }
}
