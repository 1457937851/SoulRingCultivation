using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// melee-empower-qi **S3 片**：动作 → 剑气方向映射表的离线锁（spec §3.2.2 / §3.2.4 / §3.2.6 / §3.2.7 /
    /// §3.1.7 / §3.2.5 / §4.2），以及 auto 接线、远程闸、限流作用域的锁（S5a：`dd_attackfact` 探针未恢复，其格式锁随探针留待后续单）。
    ///
    /// 为什么这么细：映射表是「玩家挥什么就出什么剑气」的唯一真源，写错一行的后果是**端内看起来仍然很正常**
    /// （剑气照发，只是方向不对），离线锁是唯一能在此刻抓住它的东西。变异靶面：
    ///   M5 `swing_longsword2` 改 H ⇒ <see cref="Lock_FinalTableA_VerbatimPerSpec"/> 炸；
    ///   M6 路径 B 段号改 0-based ⇒ <see cref="Dispatch_TableB_UsesOneBasedSegment"/> 炸；
    ///   M7 去掉 m_ranged 闸 ⇒ <see cref="Wiring_RangedGateFilledFromHitMRanged"/> 炸；
    ///   M11 删掉路径 A0（裸基名查表 A）⇒ <see cref="Dispatch_BareBaseNameHitsTableA_NoCapture"/> 炸
    ///       （端内 12-05 中键方向错回归）；
    ///   M12 对账判据删掉 `chainLevels > 1` 门 ⇒ <see cref="Reconcile_SilentWhenChainLevelsAtMostOne"/> 炸；
    ///   M13 `greatsword0` 改回 U（撤回 2026-12-05 端内实测订正）⇒ <see cref="Lock_FinalTableA_VerbatimPerSpec"/> 炸。
    ///
    /// **表 A 唯一偏离 spec 的一行**：`greatsword0=D`（spec 定稿写 U；尘端内看刀痕拍板订正，理由见 MeleeQiMapRules 该行注释）。
    ///
    /// 端内取证未做（本片零端内）：锤类 `m_attackChainLevels` 实际值未知 ⇒ 路径 A/B 两条都在，按事实自适应；
    /// 取证工具 = `dd_attackfact`（下文有格式锁 + 接线锁）。
    /// </summary>
    public sealed class MeleeQiMapRulesTests
    {
        // ============================================================================================
        // 锁 1：存在性 —— 表内每个名字都必须是动画基线里真实存在的 Trigger（只读消费，禁改基线）
        // ============================================================================================

        [Fact]
        public void Existence_EveryTableNameExistsInAnimBaseline()
        {
            HashSet<string> triggers = LoadAnimTriggers();
            Assert.Equal(110, triggers.Count);   // 基线口径守卫：读到别的文件/格式漂移会在此当场暴露

            foreach (MeleeQiTriggerRow row in MeleeQiMapRules.TriggerRows)
            {
                Assert.True(triggers.Contains(row.Trigger),
                    "表 A 的 trigger '" + row.Trigger + "' 不在 dev/baselines/anim_triggers_baseline.json 的 Trigger 集里"
                    + "（禁凭推导名乱填；锤/双手锤基名按裸名核）");
            }

            // 表 B 键按**裸名**核（动画基线里只有裸 swing_hammer / swing_sledge，spec §2.5 实证）
            foreach (MeleeQiChainRow row in MeleeQiMapRules.ChainRows)
            {
                Assert.True(triggers.Contains(row.Base),
                    "表 B 的基名 '" + row.Base + "' 不在动画基线 Trigger 集里");
            }

            // 显式「无码」行同样必须在基线里（登记的是「确实没有方向码」，不是「打错名」）
            foreach (string noCode in MeleeQiMapRules.NoCodeTriggerNames)
            {
                Assert.True(triggers.Contains(noCode), "无码行的 trigger '" + noCode + "' 不在动画基线 Trigger 集里");
            }
        }

        // ============================================================================================
        // 锁 2：定稿锁 —— 逐行码值与 spec §3.2.4 定稿一致（写死期望数组；改表必须改锁 = 显式拍板痕迹）
        // ============================================================================================

        [Fact]
        public void Lock_FinalTableA_VerbatimPerSpec()
        {
            // 与 spec §3.2.4 定稿表逐行对应（顺序也锁：行序 = 文档/对账顺序）
            string[] expected =
            {
                "swing_longsword0=H", "swing_longsword1=H", "swing_longsword2=V", "sword_secondary=T",
                "swing_axe0=D", "swing_axe1=D", "swing_axe2=U", "axe_secondary=V",
                "atgeir_attack0=T", "atgeir_attack1=T", "atgeir_attack2=T", "atgeir_secondary=R",
                "knife_stab0=H", "knife_stab1=H", "knife_stab2=T", "knife_secondary=T",
                "greatsword0=D", "greatsword1=U", "greatsword2=D", "greatsword_secondary=T",
                "battleaxe_attack0=H", "battleaxe_attack1=U", "battleaxe_attack2=V", "battleaxe_secondary=T",
                "dualaxes0=U", "dualaxes1=D", "dualaxes2=U", "dualaxes3=D", "dualaxes_secondary=H",
                "dual_knives0=U", "dual_knives1=D", "dual_knives2=T", "dual_knives_secondary=X",
                "spear_poke=T",
                "unarmed_attack0=T", "unarmed_attack1=T", "unarmed_kick=T",
                "mace_secondary=V"
            };

            var actual = new string[MeleeQiMapRules.TriggerRows.Count];
            for (int i = 0; i < MeleeQiMapRules.TriggerRows.Count; i++)
            {
                MeleeQiTriggerRow row = MeleeQiMapRules.TriggerRows[i];
                actual[i] = row.Trigger + "=" + row.Code;
            }
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void Lock_FinalTableB_VerbatimPerSpec()
        {
            // 锤三段 H/H/V（1-based 段号）、双手锤单段 V（无中键攻击，表内不登记其 secondary 行）
            Assert.Equal(new[] { "swing_hammer=H,H,V", "swing_sledge=V" }, ActualChainRows());
            Assert.Equal(3, MeleeQiMapRules.ChainRows[0].SegmentCount);
            Assert.Equal(1, MeleeQiMapRules.ChainRows[1].SegmentCount);
        }

        // ============================================================================================
        // 锁 3：闭集锁 —— 所有码 ∈ {H,V,D,U,T,R,X}（引用几何层闭集单源，禁第二份字母表）
        // ============================================================================================

        [Fact]
        public void Closure_AllCodesInGeometryClosedSet()
        {
            Assert.Equal(new[] { "H", "V", "D", "U", "T", "R", "X" }, SkillQiGeometryRules.Codes);

            for (int i = 0; i < MeleeQiMapRules.TriggerRows.Count; i++)
            {
                MeleeQiTriggerRow row = MeleeQiMapRules.TriggerRows[i];
                Assert.True(SkillQiGeometryRules.IsCode(row.Code),
                    "表 A 的 " + row.Trigger + " 用了闭集外的码 '" + row.Code + "'");
            }
            for (int i = 0; i < MeleeQiMapRules.ChainRows.Count; i++)
            {
                MeleeQiChainRow row = MeleeQiMapRules.ChainRows[i];
                for (int s = 0; s < row.SegmentCodes.Length; s++)
                {
                    Assert.True(SkillQiGeometryRules.IsCode(row.SegmentCodes[s]),
                        "表 B 的 " + row.Base + " 第 " + (s + 1) + " 段用了闭集外的码 '" + row.SegmentCodes[s] + "'");
                }
            }

            // X（交叉）已拍板入闭集（spec §9-R2，含 12-05 晚修正：一道剑气/单弹体双网格）⇒ 表内正常返回 X，不是 pending 兜底
            Assert.Equal(SkillQiGeometryRules.CodeX, MeleeQiMapRules.Resolve("", 0, 0, 0, "dual_knives_secondary"));
            Assert.True(SkillQiGeometryRules.IsCode(MeleeQiMapRules.FallbackCode));
        }

        // ============================================================================================
        // 锁 4：无重复锁 —— 表 A 键唯一、表 A 与表 B 不重叠、无码行独立
        // ============================================================================================

        [Fact]
        public void NoDuplicate_TableAUnique_AndDisjointFromTableB()
        {
            // 索引条目数 == 行数 ⇒ 表 A 内部无重复 trigger（重复行会被索引构建静默跳过，这条让它当场现形）
            Assert.Equal(MeleeQiMapRules.TriggerRowCount, MeleeQiMapRules.TriggerIndexCount);
            Assert.Equal(38, MeleeQiMapRules.TriggerRowCount);

            var triggers = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < MeleeQiMapRules.TriggerRows.Count; i++)
                Assert.True(triggers.Add(MeleeQiMapRules.TriggerRows[i].Trigger),
                    "表 A 出现重复 trigger：" + MeleeQiMapRules.TriggerRows[i].Trigger);

            // 表 B 键不得同时出现在表 A（swing_hammer 只能在一张表里）
            var chainBases = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < MeleeQiMapRules.ChainRows.Count; i++)
            {
                string b = MeleeQiMapRules.ChainRows[i].Base;
                Assert.True(chainBases.Add(b), "表 B 出现重复基名：" + b);
                Assert.False(triggers.Contains(b), "基名 '" + b + "' 同时出现在表 A 与表 B（分派会歧义）");
            }

            // 无码行：既不进表 A、也不进表 B（否则「登记无码」与「有码」自相矛盾）
            for (int i = 0; i < MeleeQiMapRules.NoCodeTriggerNames.Count; i++)
            {
                string noCode = MeleeQiMapRules.NoCodeTriggerNames[i];
                string code;
                string[] segments;
                Assert.False(MeleeQiMapRules.TryGetTriggerCode(noCode, out code), "无码行不得进表 A：" + noCode);
                Assert.False(MeleeQiMapRules.TryGetChainCodes(noCode, out segments), "无码行不得进表 B：" + noCode);
                Assert.True(MeleeQiMapRules.IsNoCodeTrigger(noCode));
            }
            Assert.False(MeleeQiMapRules.IsNoCodeTrigger("spear_poke"));
        }

        // ============================================================================================
        // 锁 5：兜底锁 —— 空名/未知名/脏值 ⇒ H（不拒发射；spec §3.2.6）
        // ============================================================================================

        [Fact]
        public void Fallback_UnknownEmptyDirty_ReturnsH()
        {
            Assert.Equal("H", MeleeQiMapRules.FallbackCode.ToUpperInvariant());
            // 与 S2 的参数包兜底常量对锁（两处口径必须一致，禁各写一份）
            Assert.Equal(MeleeQiMapRules.FallbackCode, SkillLaunchProjectileRules.FallbackDirection.ToUpperInvariant());

            // 空态
            string source;
            Assert.Equal("H", MeleeQiMapRules.Resolve(null, 0, 0, 0, null, out source));
            Assert.Equal(MeleeQiMapRules.SourceFallback, source);
            Assert.Equal("H", MeleeQiMapRules.Resolve("", 0, 0, 0, ""));
            Assert.Equal("H", MeleeQiMapRules.Resolve("   ", 0, 0, 0, "   "));

            // 未知名（镐/锄/mod 自定义动画/非攻击 trigger）
            Assert.Equal("H", MeleeQiMapRules.Resolve("swing_pickaxe", 1, 1, 0, "swing_pickaxe"));
            Assert.Equal("H", MeleeQiMapRules.Resolve("swing_hoe", 0, 0, 0, null));
            Assert.Equal("H", MeleeQiMapRules.Resolve("some_mod_weapon_swing", 4, 0, 2, "some_mod_weapon_swing3"));

            // 脏值（负段号 / 负链数 / 垃圾捕获名）
            Assert.Equal("H", MeleeQiMapRules.Resolve("swing_longsword", -1, -1, -5, "@@@"));
        }

        // ============================================================================================
        // 路径分派（spec §3.2.2 第 3 条：三条路径 + 捕获优先 + 对账）
        // ============================================================================================

        [Fact]
        public void Dispatch_CaptureNameWins_OverChainReconstruction()
        {
            // 捕获说「实际播了 swing_longsword2（三段竖劈）」，而计数拼名会得到 swing_longsword1（横斩）
            // ⇒ 必须取捕获名（地面真值，spec §3.2.2 对账规则）
            string source;
            Assert.Equal("V", MeleeQiMapRules.Resolve("swing_longsword", 3, 1, 1, "swing_longsword2", out source));
            Assert.Equal(MeleeQiMapRules.SourceCapture, source);
        }

        [Fact]
        public void Dispatch_UnknownCaptureDoesNotBlockChainReconstruction()
        {
            // 捕获槽被非攻击 trigger（jump/emote）顶掉时，不能因此把整次命中打成兜底
            string source;
            Assert.Equal("H", MeleeQiMapRules.Resolve("swing_longsword", 3, 1, 1, "jump", out source));
            Assert.Equal(MeleeQiMapRules.SourceChainNamed, source);
        }

        [Theory]
        [InlineData("swing_longsword", 0, "H")]
        [InlineData("swing_longsword", 2, "V")]
        [InlineData("swing_axe", 2, "U")]
        [InlineData("greatsword", 2, "D")]
        [InlineData("battleaxe_attack", 1, "U")]
        [InlineData("dualaxes", 3, "D")]
        [InlineData("dual_knives", 2, "T")]
        public void Dispatch_ChainLevelsGreaterThanOne_RebuildsNumberedName(string triggerBase, int cainLevel, string expected)
        {
            string source;
            Assert.Equal(expected, MeleeQiMapRules.Resolve(triggerBase, 3, 1, cainLevel, null, out source));
            Assert.Equal(MeleeQiMapRules.SourceChainNamed, source);
        }

        [Fact]
        public void Dispatch_ChainLevelsOne_DoesNotRebuild()
        {
            // chainLevels<=1 ⇒ 原版绝不发编号名（Attack.cs:411-429）⇒ 不许用「基名 + cainLevel」蒙一个键出来。
            // 注意此例的重建值恰好 = swing_longsword1（H），所以必须连 source 一起断言，否则这条锁会被值巧合骗绿。
            string source;
            Assert.Equal("H", MeleeQiMapRules.Resolve("swing_longsword", 1, 1, 1, null, out source));
            Assert.Equal(MeleeQiMapRules.SourceFallback, source);
        }

        [Fact]
        public void Dispatch_TableB_UsesOneBasedSegment()
        {
            // 锤：m_currentAttackCainLevel 是 0-based，表段号是 1-based ⇒ 段号 = cain + 1。
            // 第 3 段（cain=2）必须是 V —— 这一条就是 M6（段号改 0-based）的靶子。
            string source;
            Assert.Equal("H", MeleeQiMapRules.Resolve("swing_hammer", 3, 1, 0, null, out source));
            Assert.Equal(MeleeQiMapRules.SourceChainTable, source);
            Assert.Equal("H", MeleeQiMapRules.Resolve("swing_hammer", 3, 1, 1, null));
            Assert.Equal("V", MeleeQiMapRules.Resolve("swing_hammer", 3, 1, 2, null));
            // 双手锤只有一段 ⇒ 任何段号都是 V
            Assert.Equal("V", MeleeQiMapRules.Resolve("swing_sledge", 1, 1, 0, null));
            Assert.Equal("V", MeleeQiMapRules.Resolve("swing_sledge", 3, 1, 2, null));
        }

        [Fact]
        public void Dispatch_TableB_ClampsOutOfRange()
        {
            // 越界 CLAMP 到表长（段号 5/99 ⇒ 最后一段 V；负段号 ⇒ 第 1 段 H），绝不越界读数组
            Assert.Equal("V", MeleeQiMapRules.Resolve("swing_hammer", 3, 1, 5, null));
            Assert.Equal("V", MeleeQiMapRules.Resolve("swing_hammer", 3, 1, 99, null));
            Assert.Equal("H", MeleeQiMapRules.Resolve("swing_hammer", 3, 1, -3, null));
        }

        [Fact]
        public void Dispatch_RandomAnimsDoesNotChangeDispatch()
        {
            // 原版 chain 分支与 random 分支互斥且 chain 优先（Attack.cs:411-429）⇒ randomAnims 只回显不分派。
            // 这条锁防「有人给 randomAnims 加一条旁路分派」把 chain 结果带偏。
            string source1, source2;
            Assert.Equal(
                MeleeQiMapRules.Resolve("swing_axe", 3, 1, 1, null, out source1),
                MeleeQiMapRules.Resolve("swing_axe", 3, 4, 1, null, out source2));
            Assert.Equal(source1, source2);

            // 随机动画武器（chainLevels<=1）：精确变体名只来自捕获账本；无捕获 ⇒ 兜底，不靠 random 猜
            Assert.Equal("T", MeleeQiMapRules.Resolve("unarmed_attack", 1, 2, 0, "unarmed_attack1"));
            Assert.Equal("H", MeleeQiMapRules.Resolve("unarmed_attack", 1, 2, 0, null));
        }

        [Theory]
        [InlineData("sword_secondary", "T")]
        [InlineData("axe_secondary", "V")]
        [InlineData("mace_secondary", "V")]
        [InlineData("atgeir_secondary", "R")]
        [InlineData("dualaxes_secondary", "H")]
        [InlineData("dual_knives_secondary", "X")]
        [InlineData("knife_secondary", "T")]
        [InlineData("greatsword_secondary", "T")]
        [InlineData("battleaxe_secondary", "T")]
        [InlineData("spear_poke", "T")]
        public void Dispatch_SecondaryAndBareRows_ResolveByCapture(string captured, string expected)
        {
            // 中键/裸名/戳刺：主源 base 可能读空（m_currentAttack 为 null 的非典型路径）⇒ 捕获名是唯一来源
            string source;
            Assert.Equal(expected, MeleeQiMapRules.Resolve("", 0, 0, 0, captured, out source));
            Assert.Equal(MeleeQiMapRules.SourceCapture, source);
        }

        // ============================================================================================
        // 路径 A0：裸基名直查表 A（端内 12-05 实测修复：中键 / 长枪裸名 + 捕获超窗 ⇒ 不许掉兜底 H）
        // ============================================================================================

        [Theory]
        [InlineData("sword_secondary", "T")]
        [InlineData("dual_knives_secondary", "X")]
        [InlineData("spear_poke", "T")]
        [InlineData("axe_secondary", "V")]
        [InlineData("knife_secondary", "T")]
        [InlineData("greatsword_secondary", "T")]
        [InlineData("battleaxe_secondary", "T")]
        [InlineData("dualaxes_secondary", "H")]
        [InlineData("atgeir_secondary", "R")]
        [InlineData("mace_secondary", "V")]
        [InlineData("unarmed_kick", "T")]
        public void Dispatch_BareBaseNameHitsTableA_NoCapture(string triggerBase, string expected)
        {
            // 端内现象（12-05 晚）：中键突刺 / 双持匕首跳跃交叉斩的动画时长 > 1.5s 捕获窗 ⇒ Stop 时捕获已超窗
            // （fresh=0 被当「无捕获」）；这类武器 chainLevels = 0/1，原版第三支只发裸名（Attack.cs:430）
            // ⇒ 路径 A（编号拼名）永不成立，修前必掉兜底 H（剑气方向错）。修后 = 裸基名命中表 A 的同一行。
            // M11 靶面：删掉路径 A0 ⇒ 本用例全表炸。
            string source;
            Assert.Equal(expected, MeleeQiMapRules.Resolve(triggerBase, 0, 0, 0, null, out source));
            Assert.Equal(MeleeQiMapRules.SourceChainNamed, source);

            // 「空串捕获」与「超窗捕获」两种「无捕获」形态同样必须落到 A0（不许因缺捕获而兜底）
            Assert.Equal(expected, MeleeQiMapRules.Resolve(triggerBase, 1, 0, 0, "", out source));
            Assert.Equal(MeleeQiMapRules.SourceChainNamed, source);
            Assert.Equal(expected, MeleeQiMapRules.ResolveWithCapture(triggerBase, 0, 0, 0, triggerBase, 9f, out source));
            Assert.Equal(MeleeQiMapRules.SourceChainNamed, source);
        }

        [Fact]
        public void Dispatch_BareChainBasesAreNotTableAKeys_NoShadowingByPathA0()
        {
            // 路径 A0 的安全性证明（顺序语义 = A0 先于路径 A 的编号拼名）：表 A 里**不许**存在「某编号行的裸基名」，
            // 否则 A0 会先命中、把 chainLevels>1 的编号名解析抢走。这条锁防止未来给表 A 加行时静默破坏分派顺序。
            var keys = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < MeleeQiMapRules.TriggerRows.Count; i++)
                keys.Add(MeleeQiMapRules.TriggerRows[i].Trigger);

            for (int i = 0; i < MeleeQiMapRules.TriggerRows.Count; i++)
            {
                string trigger = MeleeQiMapRules.TriggerRows[i].Trigger;
                string stem = trigger.TrimEnd('0', '1', '2', '3');
                if (stem.Length == 0 || string.Equals(stem, trigger, StringComparison.Ordinal)) continue;
                Assert.False(keys.Contains(stem),
                    "编号行 '" + trigger + "' 的裸基名 '" + stem + "' 也是表 A 的键 ⇒ 路径 A0 会抢走编号名解析（分派歧义）");
            }

            // 连击武器裸基名逐个显式核（含表 B 两个基名：它们必须留给路径 B）
            string[] chainBases =
            {
                "swing_longsword", "swing_axe", "atgeir_attack", "knife_stab", "greatsword",
                "battleaxe_attack", "dualaxes", "dual_knives", "unarmed_attack", "swing_hammer", "swing_sledge"
            };
            for (int i = 0; i < chainBases.Length; i++)
            {
                string code;
                Assert.False(MeleeQiMapRules.TryGetTriggerCode(chainBases[i], out code),
                    "连击武器裸基名 '" + chainBases[i] + "' 出现在表 A ⇒ 路径 A0 会把编号名解析抢走");
            }

            // 顺序语义的等价行为锁：链式武器带 chainLevels=3 ⇒ 仍按段号取码（不是裸名行的码）
            string source;
            Assert.Equal("V", MeleeQiMapRules.Resolve("swing_longsword", 3, 1, 2, null, out source));
            Assert.Equal(MeleeQiMapRules.SourceChainNamed, source);
            // 双手锤（表 B 基名）任意 chainLevels ⇒ 仍走段表，不会被 A0 截走
            Assert.Equal("V", MeleeQiMapRules.Resolve("swing_sledge", 1, 1, 0, null, out source));
            Assert.Equal(MeleeQiMapRules.SourceChainTable, source);
        }

        [Fact]
        public void Reconcile_SilentWhenChainLevelsAtMostOne()
        {
            // chainLevels<=1 ⇒ 原版不发编号名 ⇒ 无「计数拼名」可比，对账必须恒 false。
            // 端内噪声（本单修掉的第二条）：捕获 'sword_secondary' 被判 ≠ 拼名 'sword_secondary0'，对诊断零信息量。
            // M12 靶面：删掉 Core 的 `if (chainLevels <= 1) return false;` ⇒ 前三条当场炸。
            Assert.False(MeleeQiMapRules.CaptureDisagreesWithChain("sword_secondary", 0, 0, "sword_secondary"));
            Assert.False(MeleeQiMapRules.CaptureDisagreesWithChain("dual_knives_secondary", 0, 0, "dual_knives_secondary"));
            Assert.False(MeleeQiMapRules.CaptureDisagreesWithChain("sword_secondary", 1, 0, "sword_secondary"));
            Assert.False(MeleeQiMapRules.CaptureDisagreesWithChain("spear_poke", 0, 0, "spear_poke"));
            Assert.False(MeleeQiMapRules.CaptureDisagreesWithChain("swing_longsword", 1, 1, "swing_longsword1"));

            // chainLevels>1 才有拼名可比：真分歧仍要报、一致时不报（锤类取证观测点不许被这道门连坐）
            Assert.True(MeleeQiMapRules.CaptureDisagreesWithChain("swing_longsword", 3, 1, "swing_longsword2"));
            Assert.False(MeleeQiMapRules.CaptureDisagreesWithChain("swing_longsword", 3, 1, "swing_longsword1"));
            Assert.True(MeleeQiMapRules.CaptureDisagreesWithChain("swing_hammer", 3, 2, "swing_hammer"));
        }

        // ============================================================================================
        // 对账（spec §3.2.2：捕获 vs 计数拼名不一致 ⇒ 取捕获名 + 留痕）
        // ============================================================================================

        [Fact]
        public void Reconcile_DisagreementIsDetectable_AndCaptureWins()
        {
            Assert.True(MeleeQiMapRules.CaptureDisagreesWithChain("swing_longsword", 3, 1, "swing_longsword2"));
            Assert.False(MeleeQiMapRules.CaptureDisagreesWithChain("swing_longsword", 3, 1, "swing_longsword1"));
            // 任一侧缺失 ⇒ 无从对账（不制造噪声）
            Assert.False(MeleeQiMapRules.CaptureDisagreesWithChain("swing_longsword", 3, 1, ""));
            Assert.False(MeleeQiMapRules.CaptureDisagreesWithChain("swing_longsword", 3, 1, null));
            Assert.False(MeleeQiMapRules.CaptureDisagreesWithChain("", 3, 1, "swing_longsword1"));
            Assert.False(MeleeQiMapRules.CaptureDisagreesWithChain("swing_longsword", 3, -1, "swing_longsword1"));

            // 分歧时解析结果 = 捕获名的码（不是拼名的码）
            string source;
            Assert.Equal("V", MeleeQiMapRules.Resolve("swing_longsword", 3, 1, 1, "swing_longsword2", out source));
            Assert.Equal(MeleeQiMapRules.SourceCapture, source);

            // 锤类取证形态：捕获「编号名」+ 计数段号一致 ⇒ 不对账噪声；不一致（例如原版发裸名而 cain=1）⇒ 报出来
            Assert.False(MeleeQiMapRules.CaptureDisagreesWithChain("swing_hammer", 3, 2, "swing_hammer2"));
            Assert.True(MeleeQiMapRules.CaptureDisagreesWithChain("swing_hammer", 3, 2, "swing_hammer"));
        }

        // ============================================================================================
        // 捕获时效窗（spec §9-R9：≤1.5s 可信）
        // ============================================================================================

        [Fact]
        public void CaptureWindow_IsOnePointFiveSeconds()
        {
            Assert.Equal(1.5f, MeleeQiMapRules.CaptureWindowSeconds);
            // 宿主常量取 Core 单源（禁第二份数字）——源码锁在 Wiring_TrackerCaptures... 里
        }

        [Theory]
        [InlineData(0f, true)]
        [InlineData(0.2f, true)]
        [InlineData(1.5f, true)]        // 闭区间下界：恰 1.5s 仍可信
        [InlineData(1.5001f, false)]
        [InlineData(2f, false)]
        [InlineData(-0.1f, false)]      // 负年龄是脏值（时钟倒流/未初始化）
        [InlineData(float.NaN, false)]  // 无捕获 = NaN
        [InlineData(float.PositiveInfinity, false)]
        [InlineData(float.NegativeInfinity, false)]
        public void CaptureWindow_FreshnessBoundaries(float age, bool expected)
        {
            Assert.Equal(expected, MeleeQiMapRules.IsCaptureFresh(age));
        }

        [Fact]
        public void ResolveWithCapture_FreshCaptureUsed_StaleCaptureIgnored()
        {
            // 窗内 ⇒ 捕获优先（V）
            string source;
            Assert.Equal("V", MeleeQiMapRules.ResolveWithCapture("swing_longsword", 3, 1, 1, "swing_longsword2", 0.4f, out source));
            Assert.Equal(MeleeQiMapRules.SourceCapture, source);

            // 超窗 ⇒ 捕获当「无捕获」，退回主源重建（swing_longsword1 = H）
            Assert.Equal("H", MeleeQiMapRules.ResolveWithCapture("swing_longsword", 3, 1, 1, "swing_longsword2", 2.5f, out source));
            Assert.Equal(MeleeQiMapRules.SourceChainNamed, source);

            // 超窗且无主源可重建 ⇒ 兜底 H + fallback 来源（运行时据此打一次性日志）
            Assert.Equal("H", MeleeQiMapRules.ResolveWithCapture(null, 0, 0, 0, "sword_secondary", 9f, out source));
            Assert.True(MeleeQiMapRules.IsFallbackSource(source));
        }

        // ============================================================================================
        // 远程命中闸（spec §3.2.5；M7 靶面）+ auto 接线
        // ============================================================================================

        [Fact]
        public void RangedGate_ExcludesLaunch_SpearThrowIsRegisteredWithoutCode()
        {
            Assert.True(MeleeQiMapRules.IsRangedHitExcluded(true));
            Assert.False(MeleeQiMapRules.IsRangedHitExcluded(false));

            // 投掷矛样本：trigger 无码（显式登记）+ 命中带 m_ranged=true ⇒ launch 块静默跳过
            Assert.True(MeleeQiMapRules.IsNoCodeTrigger("spear_throw"));
            Assert.Equal("H", MeleeQiMapRules.Resolve("spear_throw", 1, 1, 0, "spear_throw"));
            Assert.True(MeleeQiMapRules.IsRangedHitExcluded(true));
        }

        [Fact]
        public void Wiring_RangedGateFilledFromHitMRanged()
        {
            // 事实传递点（spec §4.3 最后一条）：ExecuteAttackPayload 构造 ctx 时填 hit.m_ranged
            string patches = ReadSource("src", "CombatPatches.cs");
            Assert.Contains("HitWasRanged = hit != null && hit.m_ranged", patches);

            // 消费点（第一道闸）：判据单源在 Core，去掉这行 = M7 变异
            string runtime = ReadSource("src", "SkillLaunchProjectileRuntime.cs");
            Assert.Contains("if (MeleeQiMapRules.IsRangedHitExcluded(ctx.HitWasRanged)) return 0;", runtime);
        }

        [Fact]
        public void Wiring_AutoDirectionResolvesThroughMapTable()
        {
            string runtime = ReadSource("src", "SkillLaunchProjectileRuntime.cs");

            // auto 唯一解析点：动作事实 → Core 解析（含时效窗）→ 小写 wire（造型/几何都吃它）
            Assert.Contains("MeleeActionTracker.TryReadLive(ctx.Caster, out fact);", runtime);
            Assert.Contains("MeleeQiMapRules.ResolveWithCapture(", runtime);
            Assert.Contains("MeleeQiMapRules.IsFallbackSource(source)", runtime);
            Assert.Contains("MeleeQiMapRules.CaptureDisagreesWithChain(", runtime);   // 对账日志
            // 对账调用必须把 chainLevels 一起交给 Core（否则「仅 chainLevels>1 才对账」的门形同虚设）
            Assert.Contains("fact.ChainLevels, fact.CainLevel0Based, fact.CapturedTrigger", runtime);
            Assert.Contains("return code.ToLowerInvariant();", runtime);

            // 显式码不读动作：ResolveAutoWire 只允许有一个调用点（在 auto 分支里）
            Assert.Equal(1, CountOccurrences(runtime, "ResolveAutoWire(ctx)"));
            Assert.Contains("if (string.Equals(wire, SkillLaunchParams.DirectionAuto, StringComparison.Ordinal) "
                            + "|| string.IsNullOrEmpty(wire))", runtime);

            // S2 的「auto 一律兜底 H」临时口径必须已撤（否则 auto 永远拿不到动作方向）
            Assert.DoesNotContain("S2 片一律按兜底 H", runtime);

            // 宿主不许有第二条解析路径（映射表只能经 Resolve/ResolveWithCapture 消费）
            Assert.DoesNotContain("MeleeQiMapRules.TryGetTriggerCode(", runtime);
        }

        // ============================================================================================
        // 限流作用域（spec §3.1.7 / S3 裁决：一次命中事件总帽 4，不是每条赋能各 4）
        // ============================================================================================

        [Fact]
        public void LaunchCap_SharedAcrossThreeEmpowers_TotalAtMostFour()
        {
            // 行为模型：3 条 launch 赋能，各 count=8 发；计数由**整个命中事件**共享 ⇒ 总发射 ≤ MaxLaunchesPerHit
            int shared = SimulateHitEvent(empowers: 3, shotsPerEmpower: 8, sharedCounter: true);
            Assert.Equal(SkillLaunchParams.MaxLaunchesPerHit, shared);
            Assert.True(shared <= SkillLaunchParams.MaxLaunchesPerHit);

            // 判别力证明（旧缺陷形态）：每条赋能各自清零 ⇒ 12 发，与共享口径结果必然不同
            int perEmpower = SimulateHitEvent(empowers: 3, shotsPerEmpower: 8, sharedCounter: false);
            Assert.Equal(12, perEmpower);
            Assert.NotEqual(perEmpower, shared);

            // 单条赋能不受影响（帽仍是 4）
            Assert.Equal(4, SimulateHitEvent(empowers: 1, shotsPerEmpower: 8, sharedCounter: true));
        }

        [Fact]
        public void Wiring_LaunchCounterClearedOncePerHitEvent()
        {
            string patches = ReadSource("src", "CombatPatches.cs");
            int clearAt = patches.IndexOf("int launchesThisHit = 0;", StringComparison.Ordinal);
            int collectAt = patches.IndexOf("SkillEmpowerRuntime.CollectCarryHits(", StringComparison.Ordinal);
            Assert.True(clearAt > 0, "赋能钩子入口没有清零限流计数");
            Assert.True(collectAt > clearAt, "限流计数必须在进入 CollectCarryHits 之前清零（每次命中事件一次）");
            Assert.Contains("ExecuteAttackPayload(player, __instance, hit, s_carry[i], ref launchesThisHit);", patches);
            Assert.Contains("LaunchesThisHit = launchesThisHit", patches);
            Assert.Contains("launchesThisHit = ctx.LaunchesThisHit;", patches);

            // 执行器不再「每批清零」（否则每条赋能又各自满额，总帽失效）
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            Assert.DoesNotContain("ctx.LaunchesThisHit = 0;", executor);

            // 通用语境（非赋能载体计划）仍在 launch 运行时按执行批重置（否则引导类技能跨脉冲累计到永久停发）。
            // melee-qi 切片 C（swing-launch spec §8.6 / §11.2 #19）：条件串上多了一个**合取项**
            // `!ctx.LaunchCountShared` —— 「一次 Stop = 一次发射事件」的 swing_launch 语境要让多窗口共享同一帽，
            // 就必须跳过这一句按块重置（动作与不变量都没变，只是作用域多了一档）。
            string runtime = ReadSource("src", "SkillLaunchProjectileRuntime.cs");
            int guardAt = runtime.IndexOf("if (!ctx.LaunchCountShared", StringComparison.Ordinal);
            Assert.True(guardAt > 0, "限流重置守卫缺 `!ctx.LaunchCountShared` 合取项（swing-launch spec §8.6）");
            int clearAt2 = runtime.IndexOf("ctx.LaunchesThisHit = 0;", guardAt, StringComparison.Ordinal);
            Assert.True(clearAt2 > guardAt, "合取项之后找不到按块重置计数那一句");
            // 守卫条件 + 动作整段：既要有 ReferenceEquals 原判据，也要有那道合取项
            string reset = runtime.Substring(guardAt, clearAt2 - guardAt + "ctx.LaunchesThisHit = 0;".Length);
            Assert.Contains("!ReferenceEquals(SkillEmpowerPayloadRegistry.PlanOf(SkillId(ctx)), ctx.Plan)", reset);
            Assert.Contains("ctx.LaunchesThisHit = 0;", reset);
        }

        // ============================================================================================
        // dd_attackfact 探针（spec §3.2.2 第 3 条：取证门；格式下沉 Core 才有值锁）
        // ============================================================================================
        // ============================================================================================
        // 动作捕获（主源反射名 / 辅源补丁 / 清场 / Gate b）
        // ============================================================================================

        [Fact]
        public void Wiring_TrackerReflectionFieldsMatchVanillaNames()
        {
            string tracker = ReadSource("src", "MeleeActionTracker.cs");

            // 六个字段名逐字锁（版本改名时这条锁 + 运行时一次性警告双兜底）
            Assert.Contains("AccessTools.Field(typeof(Humanoid), \"m_currentAttack\")", tracker);
            Assert.Contains("AccessTools.Field(typeof(Humanoid), \"m_currentAttackIsSecondary\")", tracker);
            Assert.Contains("AccessTools.Field(typeof(Attack), \"m_attackAnimation\")", tracker);
            Assert.Contains("AccessTools.Field(typeof(Attack), \"m_attackChainLevels\")", tracker);
            Assert.Contains("AccessTools.Field(typeof(Attack), \"m_attackRandomAnimations\")", tracker);
            Assert.Contains("AccessTools.Field(typeof(Attack), \"m_currentAttackCainLevel\")", tracker);

            // 字段取不到 ⇒ 缺省 + 一次性警告，绝不崩（spec §9 技术风险）
            Assert.Contains("WarnMissingFieldsOnce();", tracker);
            Assert.Contains("原版攻击字段缺失", tracker);

            // Gate b 双棘轮：新文件不许出现任何 catch（empty/silent 都会顶基线）
            Assert.DoesNotContain("catch (", tracker);
            Assert.DoesNotContain("catch(", tracker);
        }

        [Fact]
        public void Wiring_TrackerCapturesLocalTriggerOnly_AndClearsOnExitWorld()
        {
            string tracker = ReadSource("src", "MeleeActionTracker.cs");

            // 辅源：ZSyncAnimation.SetTrigger(string) 的只读 Postfix（string 重载显式绑定）
            Assert.Contains("[HarmonyPatch(typeof(ZSyncAnimation), \"SetTrigger\", new Type[] { typeof(string) })]", tracker);
            Assert.Contains("static void Postfix(ZSyncAnimation __instance, string __0)", tracker);

            // 只记本地玩家：组件归属 === Player.m_localPlayer（远程玩家的 trigger 走 RPC，不经本方法）
            Assert.Contains("Character owner = __instance.GetComponent<Character>();", tracker);
            Assert.Contains("owner != local", tracker);
            Assert.Contains("MeleeActionTracker.NoteLocalTrigger(__0);", tracker);

            // 单槽账本（每玩家只留最近一条）
            Assert.Contains("s_capturedTrigger = trigger;", tracker);

            // 时效窗单源：宿主取 Core 常量 + Core 判据，禁第二份 1.5
            Assert.Contains("public const float CaptureWindowSeconds = MeleeQiMapRules.CaptureWindowSeconds;", tracker);
            Assert.Contains("MeleeQiMapRules.IsCaptureFresh(fact.CapturedAge)", tracker);
            Assert.DoesNotContain("1.5f", tracker);

            // 退世界清场：账本 + 采样快照都清
            Assert.Contains("s_capturedTrigger = \"\";", tracker);
            Assert.Contains("s_hasCapture = false;", tracker);
            Assert.Contains("s_hasSample = false;", tracker);

            // 挂既有 ResetOnExitWorld 链 + 逐帧采样接线（探针取证靠它，原版挥击结束即 m_currentAttack=null）
            string plugin = ReadSource("src", "DouluoDalu.cs");
            Assert.Contains("MeleeActionTracker.ResetOnExitWorld();", plugin);
            Assert.Contains("MeleeActionTracker.Tick();", plugin);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>「一次命中事件」的发射模拟：<paramref name="sharedCounter"/> = 多赋能共享计数（S3 口径）。</summary>
        private static int SimulateHitEvent(int empowers, int shotsPerEmpower, bool sharedCounter)
        {
            int launched = 0;
            for (int e = 0; e < empowers; e++)
            {
                int counter = sharedCounter ? launched : 0;
                int firedThisEmpower = 0;
                for (int i = 0; i < shotsPerEmpower; i++)
                {
                    if (!SkillQiGeometryRules.CanLaunchMore(counter)) break;
                    counter++;
                    firedThisEmpower++;
                }
                launched = sharedCounter ? counter : launched + firedThisEmpower;
            }
            return launched;
        }

        private static string[] ActualChainRows()
        {
            var rows = new string[MeleeQiMapRules.ChainRows.Count];
            for (int i = 0; i < MeleeQiMapRules.ChainRows.Count; i++)
            {
                MeleeQiChainRow row = MeleeQiMapRules.ChainRows[i];
                rows[i] = row.Base + "=" + string.Join(",", row.SegmentCodes);
            }
            return rows;
        }

        private static HashSet<string> LoadAnimTriggers()
        {
            string path = Path.Combine(RepoRoot(), "dev", "baselines", "anim_triggers_baseline.json");
            Assert.True(File.Exists(path), "找不到动画基线文件：" + path);
            var triggers = new HashSet<string>(StringComparer.Ordinal);
            using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path)))
            {
                foreach (JsonElement el in doc.RootElement.GetProperty("Parameters").EnumerateArray())
                {
                    if (el.GetProperty("Type").GetString() == "Trigger") triggers.Add(el.GetProperty("Name").GetString());
                }
            }
            return triggers;
        }

        private static int CountOccurrences(string text, string token)
        {
            int count = 0, index = 0;
            while (true)
            {
                index = text.IndexOf(token, index, StringComparison.Ordinal);
                if (index < 0) return count;
                count++;
                index += token.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
