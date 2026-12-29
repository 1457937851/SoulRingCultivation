using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 真身普攻伤害真实化（攻击模板 P3）· **宿主面源码锁**
    //
    // 宿主工程带 Unity 依赖，离线跑不了行为 ⇒ 用真实文本子串钉「静默坏掉最难查」的六条不变量：
    //   ① 伤害替换必须在**结算之前**（晚于 `StartWithoutAnimation` ⇒ 一个数都不会生效，且看似「已实现」）；
    //   ② **必须换 `m_shared` 实例**（`ItemData.Clone()` 是浅拷贝，直接写共享件 = 污染同种怪 prefab）；
    //   ③ 不得碰 `Attack.m_damageMultiplier`（招间差异全靠原版 ModifyDamage，改了它 = 把所有招抹平）；
    //   ④ 公式唯一真源在 Core（宿主不得内联 12f/0.8f/4f/0.5f 那一套算式）；
    //   ⑤ 真身增伤必须**从账本读**（写死 60f = 拍脑袋默认值，收身/别的 buff 一律看不到）；
    //   ⑥ 伤害类型取自**武器 shared 的原主类型**，不是 `Attack.m_attackType`（后者是「怎么打」不是「打成什么」）。
    // ============================================================================================
    public sealed class TrueBodyAttackDamageHostLockTests
    {
        /// <summary>
        /// 锁①：伤害替换必须发生在结算之前，且结算用的是**队列里那件已改过 shared 的克隆武器**。
        /// </summary>
        [Fact]
        public void SourceLock01_DamageAppliedBeforeStrike()
        {
            string text = ReadSource("src", "BeastAttackRuntime.cs");
            int apply = text.IndexOf("ApplyOurDamage(weapon, soul, payload);", StringComparison.Ordinal);
            int strike = text.IndexOf("payload.StartWithoutAnimation(player, body, vis, weapon, 0f);", StringComparison.Ordinal);

            Assert.True(apply >= 0, "必须在 TryExecute 里调用 ApplyOurDamage(weapon, soul, payload)");
            Assert.True(strike >= 0, "结算点缺失（StartWithoutAnimation 的调用形态变了？）");
            Assert.True(apply < strike, "伤害替换必须早于 StartWithoutAnimation（否则原版读到的仍是怪物数值）");
            // 结算传的必须是队列里的克隆武器（改过 m_shared 的那一件），不是 prefab 原件
            Assert.Contains("private static void ApplyOurDamage(ItemDrop.ItemData weapon, SoulState soul, Attack atk)",
                text, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁②（本单最硬）：换的是**克隆出来的 SharedData 实例**，绝不直接改 prefab 共享件。
        /// <para>证据链：`ItemData.Clone()`（`ItemDrop.cs:458-463`）= `MemberwiseClone` + 新 `m_customData`，
        /// **`m_shared` 仍指向 prefab 那件 SharedData** ⇒ 直接写 `weapon.m_shared.m_damages` 会永久污染模板资产。</para>
        /// <para>★B6 同步（规格 §2.6 K7，口径卡 K7 已拍板）：旧断言钉的「单类型赋值
        /// `sd.m_damages = SkillSystem.ToDamageTypes(type, dmg)`」是**已废止的单类型塌缩缺陷**
        /// （次要元素分量全丢，端内 round1 已确证 `type=主伤(was 主伤)` 同值）；K7 拍板改为
        /// 「按怪物资产 12 分量比例分配我方总量」⇒ 本锁按新口径同步为多分量接线（**不是放宽**：
        /// 新增反向锁禁止旧单类型赋值回来，并要求宿主喂 12 分量进 Core 单源分配器）。
        /// 预留口子：若将来产品口径再改分配规则，按新口径同步本锁即可；届时必须保留
        /// 「宿主不得自算比例/余数（必须走 Core）」这条不变式。</para>
        /// </summary>
        [Fact]
        public void SourceLock02_SharedIsClonedNotMutated()
        {
            string body = MethodBody(ReadSource("src", "BeastAttackRuntime.cs"),
                "private static void ApplyOurDamage(", "private static int Allocate()");

            Assert.Contains("SkillSystem.CloneByFields(src)", body, StringComparison.Ordinal);
            Assert.Contains("weapon.m_shared = sd;", body, StringComparison.Ordinal);
            // B6（K7/§2.6）：宿主把怪物武器 12 分量原样喂给 Core 单源分配器，写回 12 分量转换重载
            Assert.Contains("new TrueBodyDamageVector(", body, StringComparison.Ordinal);
            Assert.Contains("src.m_damages.m_blunt", body, StringComparison.Ordinal);
            Assert.Contains("src.m_damages.m_fire", body, StringComparison.Ordinal);
            Assert.Contains("src.m_damages.m_frost", body, StringComparison.Ordinal);
            Assert.Contains("src.m_damages.m_poison", body, StringComparison.Ordinal);
            Assert.Contains("TrueBodyDamageSplitRules.Resolve(in asset, dmg, fallbackType)", body, StringComparison.Ordinal);
            Assert.Contains("sd.m_damages = SkillSystem.ToDamageTypes(split.Damage)", body, StringComparison.Ordinal);
            // 反向锁（B6 同步非放宽）：已废止的单类型塌缩赋值不得回来
            Assert.DoesNotContain("sd.m_damages = SkillSystem.ToDamageTypes(type, dmg)", body, StringComparison.Ordinal);
            // 反向锁：绝不能出现「直接给共享件的 m_damages 赋值」这种写法
            Assert.DoesNotContain(".m_shared.m_damages =", body, StringComparison.Ordinal);
        }

        /// <summary>锁②-b：`m_damagesPerLevel` 必须清零，否则 quality&gt;1 时原版会把每级加成叠到我们这份数值上。</summary>
        [Fact]
        public void SourceLock02b_PerLevelDamageCleared()
        {
            string body = MethodBody(ReadSource("src", "BeastAttackRuntime.cs"),
                "private static void ApplyOurDamage(", "private static int Allocate()");
            Assert.Contains("sd.m_damagesPerLevel = new HitData.DamageTypes();", body, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁③：不得给 `Attack.m_damageMultiplier` 赋值——招间差异（重拳 / 投石）由原版
        /// `ModifyDamage`（`Attack.cs:1007-1013`）乘上去，本单只换基础伤害。
        /// </summary>
        [Fact]
        public void SourceLock03_DamageMultiplierUntouched()
        {
            string text = ReadSource("src", "BeastAttackRuntime.cs");
            Assert.DoesNotContain("m_damageMultiplier =", text, StringComparison.Ordinal);
            Assert.DoesNotContain("m_damageMultiplierPerMissingHP =", text, StringComparison.Ordinal);
            Assert.DoesNotContain("m_forceMultiplier =", text, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁④：公式唯一真源在 Core。宿主只准调用 `TrueBodyAttackDamageRules.TrueBodyAttackDamage`，
        /// 不准内联那一串常数（内联 = 两份公式必然漂移）。
        /// </summary>
        [Fact]
        public void SourceLock04_CoreFormulaIsSingleSource()
        {
            string body = MethodBody(ReadSource("src", "BeastAttackRuntime.cs"),
                "private static void ApplyOurDamage(", "private static int Allocate()");
            Assert.Contains("TrueBodyAttackDamageRules.TrueBodyAttackDamage(", body, StringComparison.Ordinal);
            Assert.Contains("TrueBodyAttackDamageRules.ResolveDamageType(", body, StringComparison.Ordinal);
            // 爪伤公式的四个常数一个都不许在宿主出现（12f / 0.8f / 4f / 0.5f 的内联算式）
            Assert.DoesNotContain("12f + ", body, StringComparison.Ordinal);
            Assert.DoesNotContain("0.8f", body, StringComparison.Ordinal);
            Assert.DoesNotContain("* 4f", body, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁⑤：真身增伤**从账本读**（`StatusStat.DamagePct`）且不得写死 60f 之类默认值。
        /// <para>P3 修订（2026-12-07 尘拍板「只算一次」）：这份读数**只用于日志**，禁止传进公式
        /// （为什么见锁⑧ `SourceLock08_TrueBodyBonusPassedAsZero`）。</para>
        /// </summary>
        [Fact]
        public void SourceLock05_LedgerPctNoHardcodedDefault()
        {
            string body = MethodBody(ReadSource("src", "BeastAttackRuntime.cs"),
                "private static void ApplyOurDamage(", "private static int Allocate()");
            Assert.Contains("soul.Ledger.GetStat(StatusStat.DamagePct, Time.time)", body, StringComparison.Ordinal);
            Assert.DoesNotContain("60f", body, StringComparison.Ordinal);
            Assert.DoesNotContain("BaseDamagePct", body, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁⑥：伤害类型取武器 shared 的原主类型（`MainDamageTypeOf(src.m_damages)`），
        /// 不按 `Attack.m_attackType` 推断（那是「近战/投射物/范围」，与伤害类型正交）。
        /// </summary>
        [Fact]
        public void SourceLock06_TypeFromWeaponShared()
        {
            string text = ReadSource("src", "BeastAttackRuntime.cs");
            string body = MethodBody(text, "private static void ApplyOurDamage(", "private static int Allocate()");
            Assert.Contains("MainDamageTypeOf(src.m_damages)", body, StringComparison.Ordinal);
            Assert.Contains("SoulWeaponRules.MainDamageType(", text, StringComparison.Ordinal);
            // 类型推断里不得出现 attackType（注释里提「为什么不用它」是允许的，所以只锁赋值/调用形态）
            Assert.DoesNotContain("(int)atk.m_attackType", body, StringComparison.Ordinal);
            Assert.DoesNotContain("atk.m_attackType", body, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁⑦：魂态取不到 / 与招的魂不一致时必须**不换伤害**并告警（fail-open），
        /// 禁止瞎猜一个默认等级/环数（那会打出与账号状态无关的固定数值，最难归因）。
        /// </summary>
        [Fact]
        public void SourceLock07_MissingSoulFailsOpenWithWarning()
        {
            string text = ReadSource("src", "BeastAttackRuntime.cs");
            int guard = text.IndexOf("soul == null || !string.Equals(soul.SoulId, soulId, StringComparison.Ordinal)",
                StringComparison.Ordinal);
            Assert.True(guard >= 0, "必须有「魂态缺失/不匹配 ⇒ 沿用怪物原版伤害」的守卫");
            string tail = text.Substring(guard, Math.Min(700, text.Length - guard));
            Assert.Contains("WarnOnce(", tail, StringComparison.Ordinal);
            Assert.Contains("else", tail, StringComparison.Ordinal);
            Assert.Contains("ApplyOurDamage(weapon, soul, payload);", tail, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁⑧（P3 修订，2026-12-07 尘拍板）：传进 Core 公式的真身增伤**恒为 0**。
        /// <para><b>这条锁存在的意义</b>：模板招的命中仍是一次普通「本地玩家造成伤害」，会走
        /// `PatchCombatAttackScale`（`src/CombatPatches.cs:75-108`）→
        /// `CombatPipeline.EvaluatePlayerAttackMultiplier`（`src/Core/CombatPipeline.cs:344-377`），
        /// 那里读的正是同一个 `StatusStat.DamagePct`（含 `form:truebody:dmg` +60%）⇒ 公式里再乘一次**就是双重计算**
        /// （实测过：182.4 会被抬到 ≈291.8）。后人看到「有增伤参数却传 0」时很容易以为是 bug，本条锁 + 常量注释拦住他。</para>
        /// <para>平衡口径：真身普攻 114 × 下游 1.6 = 182.4；爪击 114 × 1.6 = 182.4 —— 同档，差异只在招的
        /// `m_damageMultiplier`。</para>
        /// </summary>
        [Fact]
        public void SourceLock08_TrueBodyBonusPassedAsZero()
        {
            string text = ReadSource("src", "BeastAttackRuntime.cs");
            string body = MethodBody(text, "private static void ApplyOurDamage(", "private static int Allocate()");

            // 零值常量必须存在且真为 0（改值即红）
            Assert.Contains("internal const float TrueBodyBonusPctHandledDownstream = 0f;", text, StringComparison.Ordinal);
            // 调用处必须传这个常量，且全方法**只有一处**调用公式（防「另加一条带 pct 的调用」混补）
            Assert.Contains("soul.SoulId, TrueBodyBonusPctHandledDownstream);", body, StringComparison.Ordinal);
            Assert.Equal(1, CountOf(body, "TrueBodyAttackDamage("));
            // 反向锁：绝不得把账本 pct 传给公式
            Assert.DoesNotContain("soul.SoulId, pct)", body, StringComparison.Ordinal);
            // 常量注释必须把「为什么不能传 pct」写明白（否则下一代看到「有参数却传 0」会当成 bug）
            Assert.Contains("PatchCombatAttackScale", text, StringComparison.Ordinal);
            Assert.Contains("被算两次", text, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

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

        private static string MethodBody(string text, string startNeedle, string endNeedle)
        {
            int start = text.IndexOf(startNeedle, StringComparison.Ordinal);
            Assert.True(start >= 0, "切片起点缺失：" + startNeedle);
            int end = text.IndexOf(endNeedle, start, StringComparison.Ordinal);
            Assert.True(end > start, "切片终点缺失：" + endNeedle);
            return text.Substring(start, end - start);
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
