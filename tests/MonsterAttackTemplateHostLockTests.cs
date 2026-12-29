using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 真身攻击模板改造 P2 · **宿主面源码锁**（宿主工程带 Unity 依赖，离线跑不了行为，用真实文本子串钉不变量）。
    ///
    /// <para>规格真源：`.scratch/truebody-v1/attack-template-spec.md` §七 P2。锁的是五条「静默坏掉最难查」的事：</para>
    /// <list type="number">
    /// <item>**必须 Clone**：共享 `Attack` 直接执行会把玩家的 character/body 写进怪物模板（R3）；</item>
    /// <item>**读池不出手**：`BeastAttackPool` 里绝不许出现 `StartWithoutAnimation`（职责越界就没人能保证 Clone）；</item>
    /// <item>**模板门**：模板分支必须由 `MonsterAttackTemplateRules.AppliesTo` 这一道门把关（BA5 起覆盖兽+Boss，器/辅助/黑名单兽挡在外面）；</item>
    /// <item>**回退开关**：`UseTemplateAttacks` 必须真的能跳过模板分支（旧路径代码仍在，且旧路径的 CSV 查找未被删）；</item>
    /// <item>**测量契约**：驱动侧的「取动画长度」API 与消费方的方法名必须一致（跨文件契约，改名不红的话端内静默回落）。</item>
    /// </list>
    /// </summary>
    public sealed class MonsterAttackTemplateHostLockTests
    {
        // ============================================================================================
        // 一、Clone 铁律（规格 R3）
        // ============================================================================================

        /// <summary>锁①：执行前必须从共享 `Attack` 克隆，且 `StartWithoutAnimation` 全类恰一处。</summary>
        [Fact]
        public void SourceLock01_RuntimeClonesSharedAttackExactlyOnce()
        {
            string text = ReadSource("src", "BeastAttackRuntime.cs");
            Assert.Contains("Attack payload = entry.Source.Clone();", text, StringComparison.Ordinal);
            Assert.Equal(1, CountOf(text, ".StartWithoutAnimation("));
            // Clone 必须发生在执行之前（顺序错了 = 用克隆的名义执行共享引用）
            Assert.True(text.IndexOf(".Clone()", StringComparison.Ordinal)
                < text.IndexOf(".StartWithoutAnimation(", StringComparison.Ordinal),
                "Clone() 必须出现在 StartWithoutAnimation() 之前");
        }

        /// <summary>
        /// 锁①-b：`StartWithoutAnimation` 的**调用**只允许出现在执行器里（读池器/接入点都不得直接调）。
        /// 锁的针带左括号：注释里大量提到这方法名（说清楚为什么必须 Clone）不该被当成调用点。
        /// </summary>
        [Fact]
        public void SourceLock01b_OnlyRuntimeMayStartAttack()
        {
            Assert.DoesNotContain("StartWithoutAnimation(", ReadSource("src", "BeastAttackPool.cs"), StringComparison.Ordinal);
            Assert.DoesNotContain("StartWithoutAnimation(", ReadSource("src", "TrueBodyInput.cs"), StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁①-c：副手永不读（端内实测所有 `m_secondaryAttack` 都是未配置默认值 ⇒ 读了只会得到假招）。
        /// 这条锁住的是「有人好心补全主/副手枚举」的回归。
        /// </summary>
        [Fact]
        public void SourceLock01c_SecondaryAttackNeverRead()
        {
            foreach (string file in new[] { "BeastAttackPool.cs", "BeastAttackRuntime.cs" })
            {
                // 针带前导点 = 真实字段访问；注释里裸提字段名（说清「为何禁读」）不算违规。
                Assert.DoesNotContain(".m_secondaryAttack", ReadSource("src", file), StringComparison.Ordinal);
            }
            string pool = ReadSource("src", "BeastAttackPool.cs");
            Assert.Contains("data.m_shared.m_attack", pool, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 二、读池边界与缓存失效
        // ============================================================================================

        /// <summary>
        /// 锁②：读池器六档全扫（不是只扫三档），且随机套只看第一套。
        /// 2026-12-07 修正：旧锁只要求三档（default/set/unarmed）⇒ B10 骷髅的 `m_randomWeapon` 档整只漏读。
        /// </summary>
        [Fact]
        public void SourceLock02_PoolReadsOnlyFirstRandomSet()
        {
            string pool = ReadSource("src", "BeastAttackPool.cs");
            Assert.Contains("humanoid.m_randomSets[0]", pool, StringComparison.Ordinal);
            Assert.DoesNotContain("m_randomSets[1]", pool, StringComparison.Ordinal);
            // 六档全部要读得到（缺一档 = 那一档的怪静默少招）
            Assert.Contains("MonsterAttackTemplateRules.ResolvePoolSources(", pool, StringComparison.Ordinal);
            Assert.Contains("humanoid.m_defaultItems", pool, StringComparison.Ordinal);
            Assert.Contains("humanoid.m_randomShield", pool, StringComparison.Ordinal);
            Assert.Contains("humanoid.m_randomWeapon", pool, StringComparison.Ordinal);
            Assert.Contains("humanoid.m_randomArmor", pool, StringComparison.Ordinal);
            Assert.Contains("humanoid.m_randomItems", pool, StringComparison.Ordinal);
            Assert.Contains("humanoid.m_unarmedWeapon", pool, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁②-a0（新增）：**叠加**而非择一——`CollectItems` 必须逐档追加，且在同一个循环里按
        /// `ResolvePoolSources` 给的顺序走 switch。一旦有人改回“命中一档就 return”，本锁红。
        /// </summary>
        [Fact]
        public void SourceLock02a0_CollectItemsIteratesEverySourceAndAppends()
        {
            string pool = ReadSource("src", "BeastAttackPool.cs");
            string body = Slice(pool, "internal static List<GameObject> CollectItems(",
                "private static void AppendAll(");

            Assert.Contains("for (int i = 0; i < sources.Count; i++)", body, StringComparison.Ordinal);
            foreach (string tier in new[]
                     {
                         "case WeaponPoolSource.DefaultItems:", "case WeaponPoolSource.RandomShield:",
                         "case WeaponPoolSource.RandomWeapon:", "case WeaponPoolSource.RandomArmor:",
                         "case WeaponPoolSource.RandomSet:", "case WeaponPoolSource.RandomItem:",
                         "case WeaponPoolSource.UnarmedWeapon:",
                     })
            {
                Assert.Contains(tier, body, StringComparison.Ordinal);
            }
            // 七档里没有任何一个 case 带 return（有 return = 后面的档全被吞掉）
            Assert.DoesNotContain("return humanoid.", body, StringComparison.Ordinal);

            // 每个 case 必须真的把**对应字段**追进去（case 留空 / 接错字段都是静默少招，无声无息）
            Assert.Contains("AppendAll(items, humanoid.m_defaultItems);", body, StringComparison.Ordinal);
            Assert.Contains("AppendFirst(items, humanoid.m_randomShield);", body, StringComparison.Ordinal);
            Assert.Contains("AppendFirst(items, humanoid.m_randomWeapon);", body, StringComparison.Ordinal);
            Assert.Contains("AppendFirst(items, humanoid.m_randomArmor);", body, StringComparison.Ordinal);
            Assert.Contains("AppendAll(items, humanoid.m_randomSets[0].m_items);", body, StringComparison.Ordinal);
            Assert.Contains("AppendRandomItems(items, humanoid.m_randomItems);", body, StringComparison.Ordinal);
            Assert.Contains("AppendOne(items, humanoid.m_unarmedWeapon.gameObject);", body, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁②-a1（新增）：随机单件档取 **索引 0**（原版 `Random.Range` 的确定性替身）；
        /// `m_randomItems` **全取且不判 chance**（工单口径：确定性优先，掷骰会让同一只怪每次招数不同）。
        /// </summary>
        [Fact]
        public void SourceLock02a1_SingleSlotTiersTakeIndexZeroAndItemsIgnoreChance()
        {
            string pool = ReadSource("src", "BeastAttackPool.cs");

            // 三个单件档共用 AppendFirst（只看 from[0]）
            Assert.Contains("private static void AppendFirst(List<GameObject> items, GameObject[] from)", pool,
                StringComparison.Ordinal);
            Assert.Contains("AppendOne(items, from[0]);", pool, StringComparison.Ordinal);
            Assert.DoesNotContain("from[1]", pool, StringComparison.Ordinal);

            // m_randomItems：逐条取 m_prefab，**不读 m_chance**（针带前导点 = 真实字段访问；注释里提字段名不算）
            Assert.Contains("Humanoid.RandomItem[] from", pool, StringComparison.Ordinal);
            Assert.Contains("entry.m_prefab", pool, StringComparison.Ordinal);
            Assert.DoesNotContain(".m_chance", pool, StringComparison.Ordinal);
            Assert.DoesNotContain("Random.Range(", pool, StringComparison.Ordinal);
            Assert.DoesNotContain("Random.value", pool, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁②-a2（新增）：空/假空 prefab 必须**跳过**而不是抛——`m_randomItems[].m_prefab` 允许为 null
        /// （原版自己就是 `if ((bool)randomItem.m_prefab && ...)`）。
        /// </summary>
        [Fact]
        public void SourceLock02a2_NullPrefabsAreSkippedNotThrown()
        {
            string pool = ReadSource("src", "BeastAttackPool.cs");
            Assert.Contains("private static void AppendOne(List<GameObject> items, GameObject go)", pool,
                StringComparison.Ordinal);
            Assert.Contains("if (go == null) return;", pool, StringComparison.Ordinal);
            Assert.Contains("if (entry == null) continue;", pool, StringComparison.Ordinal);
            Assert.DoesNotContain("throw new", Slice(pool, "internal static List<GameObject> CollectItems(",
                "/// <summary>同一条病态数据只喊一次"), StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁②-a3（新增）：`Index` 仍然用「已入池条数」生成 ⇒ 跨六档拼接后编号仍连续（0..N-1），
        /// 否则 `ResolveForSlot` 按槽位下标取招会错位/漏招。
        /// </summary>
        [Fact]
        public void SourceLock02a3_IndexStaysContiguousAcrossTiers()
        {
            string pool = ReadSource("src", "BeastAttackPool.cs");
            Assert.Contains("new MonsterAttackTemplate(drop.gameObject.name, set.Templates.Count,", pool,
                StringComparison.Ordinal);
            // Templates 与 Entries 同长同序（两个列表各自 Add 同一处，绝不能被中间某个 return 拆开）
            string body = Slice(pool, "// 出生时刻 Index 用「已入池条数」", "private static void WarnOnce(");
            int addTemplate = body.IndexOf("set.Templates.Add(template);", StringComparison.Ordinal);
            int addEntry = body.IndexOf("set.Entries.Add(new BeastAttackEntry(in template, atk, data));",
                StringComparison.Ordinal);
            Assert.True(addTemplate >= 0 && addEntry > addTemplate, "两条列表必须在同一分支里成对追加");
        }

        /// <summary>锁②-b：有效招过滤必须走 P1 单源（不许在宿主另写一条「动画名非空」）。</summary>
        [Fact]
        public void SourceLock02b_PoolFiltersThroughCoreJudgement()
        {
            string pool = ReadSource("src", "BeastAttackPool.cs");
            Assert.Contains("MonsterAttackTemplateRules.IsUsable(in template)", pool, StringComparison.Ordinal);
        }

        /// <summary>锁②-c：缓存必须在进真身与收身两处都清（只清一处 ⇒ 换魂后拿到上一只的招）。</summary>
        [Fact]
        public void SourceLock02c_PoolCacheClearedOnBeginAndReset()
        {
            string input = ReadSource("src", "TrueBodyInput.cs");
            Assert.Equal(2, CountOf(input, "BeastAttackRuntime.Reset();"));
            // 收身链路必须真的传到读池缓存（Reset 里调 Pool.Reset）
            Assert.Contains("BeastAttackPool.Reset();", ReadSource("src", "BeastAttackRuntime.cs"), StringComparison.Ordinal);
        }

        /// <summary>锁②-d：读池失败（环境未就绪）不得入缓存 —— 否则一次读档期按键会让整场 0 招。</summary>
        [Fact]
        public void SourceLock02d_UnreadablePoolIsNotCached()
        {
            string pool = ReadSource("src", "BeastAttackPool.cs");
            // Build 对环境未就绪返回 null，Get 遇到 null 直接返回共享空池且不写缓存
            Assert.Contains("if (znet == null) return null;", pool, StringComparison.Ordinal);
            Assert.Contains("if (prefab == null) return null;", pool, StringComparison.Ordinal);
            Assert.Contains("if (built == null) return s_empty;", pool, StringComparison.Ordinal);
            Assert.True(pool.IndexOf("if (built == null) return s_empty;", StringComparison.Ordinal)
                < pool.IndexOf("s_cache[soulId] = built;", StringComparison.Ordinal),
                "未就绪判断必须早于入缓存（否则空池被缓存住）");
        }

        /// <summary>
        /// 锁②-e（新增）：缓存与失效逻辑本次**未改**——仍是「soulId → 完整池」单层字典，命中直接返回，
        /// 且 `Reset()` 同时清缓存与告警去重。六档改造只改「怎么读」，不许动「怎么缓存」。
        /// </summary>
        [Fact]
        public void SourceLock02e_CacheShapeUnchanged()
        {
            string pool = ReadSource("src", "BeastAttackPool.cs");
            Assert.Contains("private static readonly Dictionary<string, BeastAttackPoolSet> s_cache =", pool,
                StringComparison.Ordinal);
            Assert.Contains("new Dictionary<string, BeastAttackPoolSet>(StringComparer.Ordinal)", pool,
                StringComparison.Ordinal);
            // 命中缓存必须在 Build 之前返回（顺序反了 = 每次按键都重读 prefab）
            int hit = pool.IndexOf("if (s_cache.TryGetValue(soulId, out cached)) return cached;", StringComparison.Ordinal);
            int build = pool.IndexOf("BeastAttackPoolSet built = Build(soulId);", StringComparison.Ordinal);
            Assert.True(hit >= 0, "缓存命中必须有");
            Assert.True(build > hit, "缓存命中必须早于 Build");
            // Reset 一处清两样（只清一样 ⇒ 换魂后拿到上一只的招/告警不再唤）
            string reset = Slice(pool, "public static void Reset()", "/// <summary>");
            Assert.Contains("s_cache.Clear();", reset, StringComparison.Ordinal);
            Assert.Contains("s_warned.Clear();", reset, StringComparison.Ordinal);
            // 仍然只有一层缓存（新增第二份池缓存会让两处失效点各自漏清）
            Assert.Equal(1, CountOf(pool, "new Dictionary<string, BeastAttackPoolSet>("));
        }

        // ============================================================================================
        // 三、适用范围门（兽+Boss，BA5 起）与回退开关
        // ============================================================================================
        /// <summary>
        /// 锁③：执行器自己也要挡一次 `AppliesTo`（不只靠接入点），且**先挡后克隆**
        /// ——「门在克隆后面」等于先污染再判死。
        /// </summary>
        [Fact]
        public void SourceLock03_RuntimeGuardsAppliesToBeforeClone()
        {
            string text = ReadSource("src", "BeastAttackRuntime.cs");
            int gate = text.IndexOf("if (!MonsterAttackTemplateRules.AppliesTo(soulId)) return false;", StringComparison.Ordinal);
            int clone = text.IndexOf("entry.Source.Clone();", StringComparison.Ordinal);
            Assert.True(gate >= 0, "执行器必须有 AppliesTo 门");
            Assert.True(clone > gate, "AppliesTo 门必须在 Clone 之前");
            // CanExecute 也必须先过同一道门（接入点在扣耐力前问它）
            Assert.Contains("public static bool CanExecute(string soulId, int slotIndex)", text, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁③-b：接入点的模板分支必须由 `UseTemplateAttacks` **且** `AppliesTo` 双重把关，
        /// 且旧路径的 CSV 计划查找必须仍在（回退开关关掉后要真的能回到旧行为）。
        /// </summary>
        [Fact]
        public void SourceLock03b_EntryPointGateAndRollbackSwitch()
        {
            string input = ReadSource("src", "TrueBodyInput.cs");
            Assert.Contains("internal static readonly bool UseTemplateAttacks = true;", input, StringComparison.Ordinal);
            Assert.Contains("if (UseTemplateAttacks && MonsterAttackTemplateRules.AppliesTo(soul.SoulId))", input,
                StringComparison.Ordinal);
            Assert.Contains("private static bool CastTemplateAttack(Player player, SoulState soul, int key, bool costStamina)",
                input, StringComparison.Ordinal);
            // 旧路径仍在：CSV 计划查找 + 旧耐力扣费 + TrueFormCastRuntime.Play 一个都不许被删
            Assert.Contains("SkillPrimitiveRunner.TryGetPlan(binding.Value.SkillId, out plan)", input, StringComparison.Ordinal);
            Assert.Contains("TrueFormCastRuntime.Play(player, soul.SoulId, binding.Value.SkillId,", input,
                StringComparison.Ordinal);
        }

        /// <summary>锁③-c：回退开关必须是 readonly（const 会让旧路径被 CS0162 判不可达 ⇒ Gate a 直接红）。</summary>
        [Fact]
        public void SourceLock03c_RollbackSwitchMustNotBeConst()
        {
            string input = ReadSource("src", "TrueBodyInput.cs");
            Assert.DoesNotContain("const bool UseTemplateAttacks", input, StringComparison.Ordinal);
        }

        /// <summary>锁③-d：槽技路径的缺口位不得再无条件早退（模板招没有 CSV 行，一律当缺口就永远放不出）。</summary>
        [Fact]
        public void SourceLock03d_SlotGapNoLongerAlwaysBlocks()
        {
            string input = ReadSource("src", "TrueBodyInput.cs");
            Assert.Contains("bool template = UseTemplateAttacks && MonsterAttackTemplateRules.AppliesTo(s_soulId);",
                input, StringComparison.Ordinal);
            Assert.Contains("if (!template && (binding == null || (binding.Value.IsGap && !binding.Value.IsMechanic)))",
                input, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁③-e：池为空（prefab 无 Humanoid / 读不出有效招）时**整只魂回落旧路径**——
        /// 否则「读不到招」会把一整只兽变成无攻击可用（比改造前更差），而日志只会显示「没有第 N 招」。
        /// </summary>
        [Fact]
        public void SourceLock03e_EmptyPoolFallsBackToLegacyPath()
        {
            string input = ReadSource("src", "TrueBodyInput.cs");
            int poolCheck = input.IndexOf("if (BeastAttackPool.Get(soul.SoulId).Count > 0)", StringComparison.Ordinal);
            int legacy = input.IndexOf("以下为旧路径", StringComparison.Ordinal);
            Assert.True(poolCheck >= 0, "必须有「池非空才进模板分支」的判定");
            Assert.True(legacy > poolCheck, "旧路径代码必须仍在回落分支之后（回退开关 + 池空回落都靠它）");
        }

        // ============================================================================================
        // 四、消耗顺序与延迟结算
        // ============================================================================================

        /// <summary>
        /// 锁④：模板招的消耗顺序 = 查耐力 → 排程 → 扣耐力 → 记 CD。
        /// 「先扣后排」会让排程失败（队列满/无此招）也白扣耐力与 CD。
        /// </summary>
        [Fact]
        public void SourceLock04_StaminaChargedOnlyAfterScheduling()
        {
            string input = ReadSource("src", "TrueBodyInput.cs");
            string body = Slice(input, "private static bool CastTemplateAttack",
                "// M5-05 切片 B：真身结束虚弱施加");
            int have = body.IndexOf("player.HaveStamina(AttackStaminaCost)", StringComparison.Ordinal);
            int exec = body.IndexOf("BeastAttackRuntime.TryExecute(", StringComparison.Ordinal);
            int use = body.IndexOf("player.UseStamina(AttackStaminaCost)", StringComparison.Ordinal);
            int cd = body.IndexOf("s_cdUntil[key] = Time.time", StringComparison.Ordinal);
            Assert.True(have >= 0 && exec > have, "必须先查耐力、后执行排程");
            Assert.True(use > exec, "耐力只能在排程成功之后才扣");
            Assert.True(cd > exec, "CD 只能在排程成功之后才记");
            // 与旧路径同一句话：绝不写 soul.Cooldowns（污染读档）——锁写入形态，不锁注释里提到的字段名
            Assert.DoesNotContain("soul.Cooldowns[", body, StringComparison.Ordinal);
            Assert.DoesNotContain("soul.Cooldowns.Add(", body, StringComparison.Ordinal);
            Assert.DoesNotContain("soul.Cooldowns.Remove(", body, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁④-b：结算必须发生在 Tick 里、且 Tick 早于 `TrueBodyInput.Tick` 的全部早退分支
        /// （排在 `!IsActive` 之后 ⇒ 真身刚好到期的最后一招会被永远跳过）。
        /// </summary>
        [Fact]
        public void SourceLock04b_TickAdvancesQueueBeforeEarlyReturns()
        {
            string input = ReadSource("src", "TrueBodyInput.cs");
            int advance = input.IndexOf("BeastAttackRuntime.Tick(player);", StringComparison.Ordinal);
            int earlyReturn = input.IndexOf("if (player == null || soul == null || !IsActive) return;", StringComparison.Ordinal);
            Assert.True(advance >= 0, "Tick 必须推进在飞队列");
            Assert.True(earlyReturn > advance, "队列推进必须早于 !IsActive 早退");
            Assert.Equal(1, CountOf(input, "BeastAttackRuntime.Tick(player);"));
        }

        /// <summary>
        /// 锁④-c：丢弃判据必须包含「真身已结束」（换魂/死亡/到期），否则会隔一次变身补刀。
        /// </summary>
        [Fact]
        public void SourceLock04c_PendingDroppedWhenTrueBodyEnds()
        {
            string runtime = ReadSource("src", "BeastAttackRuntime.cs");
            Assert.Contains("TrueBodyInput.ActiveSoulId", runtime, StringComparison.Ordinal);
            Assert.Contains("player.IsDead()", runtime, StringComparison.Ordinal);
            Assert.Contains("Clear(i);", runtime, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 五、动画长度测量契约（跨文件）
        // ============================================================================================

        /// <summary>
        /// 锁⑤：驱动侧取长度 API 与消费方调用必须同名同签名（改名不红 ⇒ 端内静默回落 0.5s，极难察觉）。
        /// </summary>
        [Fact]
        public void SourceLock05_MeasurementContractMatches()
        {
            const string signature =
                "public static bool TryConsumeMeasuredAttackLength(Player source, string triggerName, out float length)";
            Assert.Contains(signature, ReadSource("src", "BeastTrueFormAnim.cs"), StringComparison.Ordinal);
            Assert.Contains("DdTrueFormAnimDriver.TryConsumeMeasuredAttackLength(", ReadSource("src", "BeastAttackRuntime.cs"),
                StringComparison.Ordinal);
        }

        /// <summary>锁⑤-b：发布点必须挂钩在既有的测量方法里（换到别处就等于没在正确时机读数）。</summary>
        [Fact]
        public void SourceLock05b_PublishInsideExistingMeasurement()
        {
            string driver = ReadSource("src", "BeastTrueFormAnim.cs");
            Assert.Contains("PublishMeasuredAttackLength(length);", driver, StringComparison.Ordinal);
            int measured = driver.IndexOf("private void UpdateCastLockMeasurement()", StringComparison.Ordinal);
            int publish = driver.IndexOf("PublishMeasuredAttackLength(length);", StringComparison.Ordinal);
            Assert.True(publish > measured, "发布必须在 UpdateCastLockMeasurement 之后（同一方法内）");
            // 只发布本地玩家自己克隆体的读数（远端观察到的克隆体不得参与本地判定排程）
            Assert.Contains("if (Source == null || Source != Player.m_localPlayer) return;", driver, StringComparison.Ordinal);
            // trigger 名要随 trigger 一起记下来（否则消费方无法按名字判等）
            Assert.Contains("_castTriggerName = name;", driver, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 六、层掩码兜底（原版只在 Attack.Start 里初始化）
        // ============================================================================================

        /// <summary>
        /// 锁⑥：必须存在掩码兜底，且用**派生类**（不是反射）：`StartWithoutAnimation` 不做初始化，
        /// 掩码为 0 时判定一个都不命中（动作照播、伤害永不出）。
        /// </summary>
        [Fact]
        public void SourceLock06_MaskBootstrapExistsWithoutReflection()
        {
            string runtime = ReadSource("src", "BeastAttackRuntime.cs");
            Assert.Contains("internal sealed class DdAttackMaskBootstrap : Attack", runtime, StringComparison.Ordinal);
            Assert.Contains("DdAttackMaskBootstrap.EnsureReady();", runtime, StringComparison.Ordinal);
            foreach (string file in new[] { "BeastAttackRuntime.cs", "BeastAttackPool.cs", "TrueBodyInput.cs" })
            {
                Assert.DoesNotContain("System.Reflection", ReadSource("src", file), StringComparison.Ordinal);
                Assert.DoesNotContain("GetField(\"m_attackMask\"", ReadSource("src", file), StringComparison.Ordinal);
            }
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
