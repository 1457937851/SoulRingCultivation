using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 被动单源化（记债①）核心不变量：被动数值唯一权威源 = 账本 passive:perm:* 条目。
    /// - Core 单测钉住 GetStatBySourcePrefix 的过滤/过期/层数语义，以及「桥挂账值 == 聚合值 == 旧镜像值」
    ///   的行为零变化等式（旧 PopulateSoulFieldsFromAggregate 逐字段抄写 agg，桥也逐槽位原值挂账）。
    /// - 源码锁钉住：37 个 SoulState.Passive* 镜像字段与 Clear/Populate 两方法在全 src 绝迹；
    ///   探针/面板/战斗读取点统一走账本（DdBuffs.GetPassive / DdBuffs.Get）。
    /// </summary>
    public sealed class PassiveSingleSourceTests
    {
        private const string PermPrefix = "passive:perm:";

        // ---------------- Core 单测：GetStatBySourcePrefix ----------------

        [Fact]
        public void GetStatBySourcePrefix_FiltersByPrefixAndStat()
        {
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest { SourceKey = PermPrefix + "attack_speed_pct", Stat = StatusStat.AttackSpeedPct, Value = 12f, Duration = float.PositiveInfinity }, 10f);
            ledger.Apply(new StatusRequest { SourceKey = "buff:atk_speed", Stat = StatusStat.AttackSpeedPct, Value = 30f, Duration = 60f }, 10f);
            ledger.Apply(new StatusRequest { SourceKey = "passive:truebody:attack_speed_pct", Stat = StatusStat.AttackSpeedPct, Value = 5f, Duration = 60f }, 10f);
            ledger.Apply(new StatusRequest { SourceKey = PermPrefix + "damage_pct", Stat = StatusStat.DamagePct, Value = 8f, Duration = float.PositiveInfinity }, 10f);

            // 只取 perm 前缀 + 指定 stat：临时 buff / 真身 / 其它 stat 一律不串入
            Assert.Equal(12f, ledger.GetStatBySourcePrefix(StatusStat.AttackSpeedPct, PermPrefix, 10f), 3);
            Assert.Equal(8f, ledger.GetStatBySourcePrefix(StatusStat.DamagePct, PermPrefix, 10f), 3);
            Assert.Equal(5f, ledger.GetStatBySourcePrefix(StatusStat.AttackSpeedPct, "passive:truebody:", 10f), 3);
            // 全来源合成仍走 GetStat（12+30+5=47）
            Assert.Equal(47f, ledger.GetStat(StatusStat.AttackSpeedPct, 10f), 3);
        }

        [Fact]
        public void GetStatBySourcePrefix_AfterLedgerClear_ReturnsZero()
        {
            // D1 缺陷的结构性修复：dd_buffclear（Ledger.Clear）后探针读法与实效同源归 0，
            // 不再有「镜像有值、实际无加成」的分叉。
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest { SourceKey = PermPrefix + "damage_pct", Stat = StatusStat.DamagePct, Value = 15f, Duration = float.PositiveInfinity }, 10f);
            Assert.Equal(15f, ledger.GetStatBySourcePrefix(StatusStat.DamagePct, PermPrefix, 10f), 3);
            ledger.Clear();
            Assert.Equal(0f, ledger.GetStatBySourcePrefix(StatusStat.DamagePct, PermPrefix, 10f), 3);
        }

        [Fact]
        public void GetStatBySourcePrefix_RespectsExpiry_AndKeepsPermanent()
        {
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest { SourceKey = PermPrefix + "hp_regen", Stat = StatusStat.HpRegen, Value = 2.5f, Duration = 10f }, 10f);
            ledger.Apply(new StatusRequest { SourceKey = PermPrefix + "spirit_regen", Stat = StatusStat.SpiritRegen, Value = 3.5f, Duration = float.PositiveInfinity }, 10f);

            Assert.Equal(2.5f, ledger.GetStatBySourcePrefix(StatusStat.HpRegen, PermPrefix, 15f), 3);
            Assert.Equal(0f, ledger.GetStatBySourcePrefix(StatusStat.HpRegen, PermPrefix, 25f), 3);
            Assert.Equal(3.5f, ledger.GetStatBySourcePrefix(StatusStat.SpiritRegen, PermPrefix, 999f), 3);
        }

        [Fact]
        public void GetStatBySourcePrefix_DoesNotApplyCaps()
        {
            // 口径：被动聚合在 PassiveEngine 内已按抗性/冷却封顶，挂账值即最终值；
            // 前缀读法原样返回（与旧镜像抄写 agg 的口径一致），不做二次钳制。
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest { SourceKey = PermPrefix + "attack_speed_pct", Stat = StatusStat.AttackSpeedPct, Value = 300f, Duration = float.PositiveInfinity }, 10f);
            Assert.Equal(300f, ledger.GetStatBySourcePrefix(StatusStat.AttackSpeedPct, PermPrefix, 10f), 3);
            Assert.Equal(100f, ledger.GetStat(StatusStat.AttackSpeedPct, 10f), 3); // GetStat 仍按默认上限 100 钳
        }

        [Fact]
        public void GetStatBySourcePrefix_EmptyPrefix_ReturnsZero()
        {
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest { SourceKey = PermPrefix + "damage_pct", Stat = StatusStat.DamagePct, Value = 15f, Duration = float.PositiveInfinity }, 10f);
            Assert.Equal(0f, ledger.GetStatBySourcePrefix(StatusStat.DamagePct, "", 10f), 3);
            Assert.Equal(0f, ledger.GetStatBySourcePrefix(StatusStat.DamagePct, null, 10f), 3);
        }

        [Fact]
        public void GetStatBySourcePrefix_CountsStacks()
        {
            var ledger = new StatusLedger();
            var req = new StatusRequest { SourceKey = PermPrefix + "damage_pct", Stat = StatusStat.DamagePct, Value = 10f, MaxStacks = 3, Duration = float.PositiveInfinity };
            ledger.Apply(req, 10f);
            ledger.Apply(req, 11f);
            // EffectiveValue = Value * Stacks，与 GetStat 同口径
            Assert.Equal(20f, ledger.GetStatBySourcePrefix(StatusStat.DamagePct, PermPrefix, 12f), 3);
        }

        [Fact]
        public void BridgeSync_PrefixReadEqualsAggregate_ForAll34Slots()
        {
            // 行为零变化等式：旧镜像 = PopulateSoulFieldsFromAggregate 逐字段抄 agg；
            // 新探针 = GetStatBySourcePrefix 读桥挂账值。桥逐槽位原值挂账 ⇒ 两者逐槽位相等。
            // 34 个自用槽各写一行样本：批 1 的单键写侧帽（内置 max × 4，2026-12-23 由 ×2 翻倍）与键数上限 3 让「一行写满 34 槽」不再可能，
            // 故按每行 ≤3 槽拆成 12 行——各槽只出现一次（不触发同槽 0.7 递减），等式语义不变。
            var entries = new List<PassiveSkillEntry>
            {
                // 3 行 ⇒ 键数系数 0.5（每键上限 = 基础帽的一半）；12 行各槽只出现一次 ⇒ 不触发同槽递减
                Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None,
                    "hp_max_pct=6;hp_max_flat=15;damage_pct=10", slot: 1),
                Row("W01_P02", PassiveMode.Permanent, PassiveTrigger.None,
                    "spirit_max=15;spirit_regen=2;hp_regen=1.5", slot: 2),
                Row("W01_P03", PassiveMode.Permanent, PassiveTrigger.None,
                    "res_all_pct=5;phys_res_pct=10;elem_res_pct=6", slot: 3),
                Row("W01_P04", PassiveMode.Permanent, PassiveTrigger.None,
                    "fire_res_pct=10;frost_res_pct=8;lightning_res_pct=9", slot: 4),
                Row("W01_P05", PassiveMode.Permanent, PassiveTrigger.None,
                    "poison_res_pct=7;lifesteal_pct=6;crit_chance_pct=10", slot: 5),
                Row("W01_P06", PassiveMode.Permanent, PassiveTrigger.None,
                    "crit_damage_pct=10;attack_speed_pct=12;move_speed_pct=7", slot: 6),
                Row("W01_P07", PassiveMode.Permanent, PassiveTrigger.None,
                    "cooldown_pct=6;next_attack_pct=18;shield_hp=20", slot: 7),
                Row("W01_P08", PassiveMode.Permanent, PassiveTrigger.None,
                    "stamina_max=20;stamina_regen=0.6;stamina_cost_pct=-6", slot: 8),
                Row("W01_P09", PassiveMode.Permanent, PassiveTrigger.None,
                    "carry_weight=30;swim_speed_pct=12;stagger_pct=6", slot: 9),
                Row("W01_P10", PassiveMode.Permanent, PassiveTrigger.None,
                    "knockback_pct=8;affinity=8;armor_flat=3", slot: 1),
                Row("W01_P11", PassiveMode.Permanent, PassiveTrigger.None,
                    "armor_pct=8;block_value=20;block_reduce_pct=6", slot: 2),
                Row("W01_P12", PassiveMode.Permanent, PassiveTrigger.None,
                    "fall_dmg_reduce_pct=15", slot: 3)
            };
            var agg = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W01" });
            var ledger = new StatusLedger();
            PassiveLedgerBridge.SyncAggregate(ledger, PermPrefix, agg, float.PositiveInfinity, 10f, "被动", "七杀剑", includeShield: true);

            int nonZero = 0;
            for (int i = 0; i < PassiveSlotKeys.SlotCount; i++)
            {
                var slot = (PassiveSlot)i;
                StatusStat stat;
                if (PassiveSlotKeys.IsTargetSide(slot))
                {
                    // 对敌槽（hit_slow_pct）无账本映射，不在本等式范围内（见 PassiveHitSlowTests 的词表锁）
                    Assert.False(PassiveSlotLedgerMap.TryToStatusStat(slot, out stat));
                    continue;
                }
                Assert.True(PassiveSlotLedgerMap.TryToStatusStat(slot, out stat));
                float expected = agg.Get(slot);
                if (Math.Abs(expected) > 0.0001f) nonZero++;
                Assert.Equal(expected, ledger.GetStatBySourcePrefix(stat, PermPrefix, 10f), 3);
            }
            Assert.True(nonZero >= 30, "样本应覆盖绝大多数槽位，实际非零槽位=" + nonZero);

            // 账本单独清空（dd_buffclear 路径）→ 全槽位归 0，探针与实效同步失效
            ledger.Clear();
            for (int i = 0; i < PassiveSlotKeys.SlotCount; i++)
            {
                StatusStat stat;
                if (!PassiveSlotLedgerMap.TryToStatusStat((PassiveSlot)i, out stat)) continue;
                Assert.Equal(0f, ledger.GetStatBySourcePrefix(stat, PermPrefix, 10f), 3);
            }
        }

        [Fact]
        public void SyncShieldSlot_ClampsToCap_PrefixReadIsRemainingShield()
        {
            // 契约（有意差异，防将来被当 bug 修掉）：dd_passives 的 shield+ = 账本剩余护盾，
            // 受 ShieldMaxCap headroom 钳制、随吸收衰减；不再等于旧镜像的 agg 请求值。
            // 生产 Refresh 路径 = SyncAggregate(includeShield:false) + SyncShieldSlot(shieldCap)。
            var entries = new List<PassiveSkillEntry>
            {
                Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "shield_hp=40", slot: 1)
            };
            var agg = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W01" });
            Assert.Equal(40f, agg.ShieldHp, 3);

            var ledger = new StatusLedger();
            PassiveLedgerBridge.SyncAggregate(ledger, PermPrefix, agg, float.PositiveInfinity, 10f, "被动", "七杀剑", includeShield: false);
            PassiveLedgerBridge.SyncShieldSlot(ledger, PermPrefix, agg, float.PositiveInfinity, 10f, "被动", "七杀剑", shieldMaxCap: 20f);

            // 请求 40、cap 20 ⇒ 挂账 20，探针读 20（旧镜像会显示 40）
            Assert.Equal(20f, ledger.GetStatBySourcePrefix(StatusStat.ShieldHP, PermPrefix, 10f), 3);
            // 吸收 5 ⇒ 剩余 15，探针随实效衰减
            var absorb = ledger.AbsorbWithShield(5f, 10f);
            Assert.Equal(5f, absorb.Absorbed, 3);
            Assert.Equal(15f, ledger.GetStatBySourcePrefix(StatusStat.ShieldHP, PermPrefix, 10f), 3);
        }

        // ---------------- 源码锁：镜像字段绝迹 + 读取点单源 ----------------

        [Fact]
        public void SourceLock_PermPrefixConstants_AreEqual()
        {
            // passive:perm: 双常量相等锁：Core 侧 StatusGridFormatter.PermanentPassivePrefix（面板过滤）
            // 与宿主侧 PassiveRuntime.PermSourcePrefix（挂账）各写一次，漂移即分叉。
            // PassiveRuntime 是 Unity 侧不可 xUnit 直调，用源码锁钉字面量。
            Assert.Equal("passive:perm:", StatusGridFormatter.PermanentPassivePrefix);
            string runtime = ReadSource("src", "PassiveRuntime.cs");
            Assert.Contains("public const string PermSourcePrefix = \"passive:perm:\";", runtime);
        }

        [Fact]
        public void SourceLock_MirrorFieldsAndWriters_AreGoneFromAllSrc()
        {
            // 37 个镜像字段名 + 两个写/清方法名，在全 src（剔注释后）不允许再出现。
            // 这是「被动数值单源 = 账本」的结构性钉子：任何重新引入镜像的改动都会红。
            var mirror = new Regex(
                @"\bPassive(?:HpPct|DmgPct|ResAll|Spirit|Lifesteal|ResBlunt|ResSlash|ResPierce|ResChop|ResFire|ResFrost|ResLightning|ResPoison|"
                + @"HpMaxFlat|SpiritRegen|HpRegen|AffinityPct|CooldownPct|CritChancePct|CritDamagePct|AttackSpeedPct|MoveSpeedPct|"
                + @"ArmorFlat|ArmorPct|PhysResPct|ElemResPct|BlockValue|BlockReducePct|StaminaMax|StaminaRegen|StaminaCostPct|CarryWeight|SwimSpeedPct|"
                + @"StaggerPct|KnockbackPct|FallDmgReducePct|ShieldHp)\b");
            foreach (string file in SrcFiles())
            {
                string code = StripComments(ReadSource(file));
                Assert.False(mirror.IsMatch(code), file + " 重新引入了 Passive* 镜像字段（被动单源化记债①禁止）");
                Assert.DoesNotContain("ClearAllPassiveFields", code);
                Assert.DoesNotContain("PopulateSoulFieldsFromAggregate", code);
            }
        }

        [Fact]
        public void SourceLock_DdPassivesProbe_ReadsLedgerViaGetPassive()
        {
            string code = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            string body = ExtractMethodBody(code, "private static void DdPassives(Terminal.ConsoleEventArgs args)");

            // 回归断言依赖的三个关键维度必须走账本读法
            Assert.Contains("DdBuffs.GetPassive(s, StatusStat.AttackSpeedPct)", body);
            Assert.Contains("DdBuffs.GetPassive(s, StatusStat.SpiritRegen)", body);
            Assert.Contains("DdBuffs.GetPassive(s, StatusStat.CritDamagePct)", body);
            Assert.Contains("DdBuffs.GetPassive(s, StatusStat.MaxHpPct)", body);
            Assert.Contains("DdBuffs.GetPassive(s, StatusStat.ShieldHP)", body);
            // 30 个维度读点（5 基础 + 4 元素抗 + 21 扩展）；物理四细分抗无独立通道，保持字面量 0.00
            Assert.Equal(30, CountOf(body, "DdBuffs.GetPassive("));
            Assert.Contains("dd: res blunt+0.00 slash+0.00 pierce+0.00 chop+0.00", body);
            // 模式门保留（legacy 不打印 passive_v2 行，输出形状不变）
            Assert.Contains("if (s.PassiveV2Active)", body);
        }

        [Fact]
        public void SourceLock_DdSkillsSummary_ReadsLedgerViaGetPassive()
        {
            string code = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            Assert.Contains("DdBuffs.GetPassive(soul, StatusStat.MaxHpPct)", code);
            Assert.Contains("DdBuffs.GetPassive(soul, StatusStat.DamagePct)", code);
            Assert.Contains("DdBuffs.GetPassive(soul, StatusStat.ResAllPct)", code);
            Assert.Contains("DdBuffs.GetPassive(soul, StatusStat.SpiritMaxFlat)", code);
            // 吸血直接读百分点通道（旧镜像存小数再 *100，新读法无换算）
            Assert.Contains("DdBuffs.GetPassive(soul, StatusStat.LifestealPct)", code);
        }

        [Fact]
        public void SourceLock_GetPassive_IsSingleWrapperDelegatingToPermPrefix()
        {
            string code = StripComments(ReadSource("src", "DdBuffs.cs"));
            Assert.Equal(1, CountOf(code, "public static float GetPassive(SoulState soul, StatusStat stat)"));
            string body = ExtractMethodBody(code, "public static float GetPassive(SoulState soul, StatusStat stat)");
            Assert.Contains("soul.Ledger.GetStatBySourcePrefix(stat, PassiveRuntime.PermSourcePrefix, Time.time)", body);
        }

        [Fact]
        public void SourceLock_RefreshWritesLedgerOnly_LegacyPurgeIntact()
        {
            string code = StripComments(ReadSource("src", "PassiveRuntime.cs"));
            string body = ExtractMethodBody(code, "public static void Refresh(SoulState soul)");

            // V2 分支：聚合快照 + 桥挂账（唯一数值写入路径）
            Assert.Contains("soul.PassiveAggregate = agg;", body);
            Assert.Contains("PassiveLedgerBridge.SyncAggregate(", body);
            Assert.Contains("PassiveLedgerBridge.SyncShieldSlot(", body);
            // legacy 分支：清账本 passive: 前缀（等价于旧「清零镜像」，读取点自然归 0）
            Assert.Contains("soul.Ledger.RemoveBySourcePrefix(\"passive:\");", body);
            Assert.Contains("soul.PassiveV2Active = false;", body);
        }

        [Fact]
        public void SourceLock_GatedMirrorTerms_RemovedAtAllConsumers()
        {
            // 旧 (v2 ? 0f : Passive*) 门控恒为 0（legacy 分支只清零不写值），删除后各消费点的新形态：
            string view = StripComments(ReadSource("src", "CraftingTabStatsView.cs"));
            Assert.Contains("AtkSpeedPct = DdBuffs.Get(soul, StatusStat.AttackSpeedPct),", view);
            Assert.Contains("StatusMaxHpPct = DdBuffs.Get(soul, StatusStat.MaxHpPct),", view);
            Assert.Contains("LifestealPct = soul.BoneLifesteal * 100f + DdBuffs.Get(soul, StatusStat.LifestealPct),", view);
            Assert.DoesNotContain("bool v2 = soul.PassiveV2Active;", view);

            string combat = StripComments(ReadSource("src", "CombatPatches.cs"));
            Assert.Contains("float totalLifesteal = soul.BoneLifesteal", combat);
            Assert.Contains("ResBluntPct = s != null ? s.ResBlunt : 0f,", combat);
            Assert.Contains("PassiveOrBoneResAllPct = s != null ? s.BoneResAll : 0f,", combat);

            string monster = StripComments(ReadSource("src", "MonsterYear.cs"));
            Assert.Contains("float baseHpPct = soul.AffixHpPct + soul.BoneHpPct;", monster);

            string soul = StripComments(ReadSource("src", "DouluoDalu.cs"));
            Assert.Contains("return AffixDmgPct + BoneDmgPct;", soul);
            // 魂力上限必须同时含 基础值 + 魂骨固增 + Buff 固增 + 溢出年份加成（超限强吸溢出波新增末项）。
            // 拆成两条单行子串：不跨行写断言，避开 CRLF/LF 换行差异（源码按字节读入，混行时会假红）。
            Assert.Contains("+ BoneSpiritFlat + DdBuffs.Get(this, StatusStat.SpiritMaxFlat)", soul);
            Assert.Contains("+ RingOverflowSpiritFlat;", soul);
            // BonusText 被动段改读账本
            Assert.Contains("DdBuffs.GetPassive(this, StatusStat.MaxHpPct), DdBuffs.GetPassive(this, StatusStat.DamagePct), DdBuffs.GetPassive(this, StatusStat.ResAllPct));", soul);
        }

        // ---------------- helpers ----------------

        private static PassiveSkillEntry Row(string skillId, PassiveMode mode, PassiveTrigger trigger, string effects, string condition = "", int slot = 1)
        {
            Assert.True(SkillParamRules.TryParseEffects(effects, out var effMap, out string err1), err1);
            Assert.True(SkillParamRules.TryParseCondition(trigger, condition, out var condMap, out string err2), err2);
            return new PassiveSkillEntry(new PassiveSkillRowV2
            {
                SkillId = skillId,
                WuhunId = skillId.Substring(0, 3),
                Slot = slot,
                NameBase = skillId,
                DisplayDesc = skillId,
                Mode = mode,
                Trigger = trigger,
                Condition = condMap,
                Effects = effMap
            }, 10f, 1);
        }

        private static IEnumerable<string> SrcFiles()
        {
            string root = Path.Combine(RepoRoot(), "src");
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string norm = file.Replace('\\', '/');
                if (norm.Contains("/bin/") || norm.Contains("/obj/")) continue;
                yield return file;
            }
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

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string ExtractMethodBody(string text, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(text, signature);
        }
    }
}