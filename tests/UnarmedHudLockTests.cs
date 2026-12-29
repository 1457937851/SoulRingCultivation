using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 器武魂「留包即可」波 · G 片（规格 cast-gate-spec-draft.md §0 A2 / §5-1/§5-3/§5-4/§5-5）。
    //
    // 本片五件事，逐件有锁：
    //   ① Core 纯函数 `HudLockRules.ShouldLockForUnarmed` —— 5 布尔 **32 组全真值表**逐行手写期望
    //      （toggleActive=1 ⇒ 恒 false；toggleActive=0 时**逐位等于** C 片施法门 `ShouldDenyUnarmedCast`）；
    //   ② HUD 灰锁接线 —— `FillNormalSlot` 签名逐字不变（`ProbeWaveBTests` 另有 6 参调用串锁），
    //      判据只经 `HudLockRules.ShouldLockForUnarmed` 这条唯一路线，且**禁用** `SkillDefinitionLookup.Find`
    //      （全库深拷贝；HUD 0.15s × 9 槽 ≈ 每秒 60 次）；手持判据必须走「含隐藏槽」那一对助手；
    //   ③ 属性面板改按背包读 —— `ReadWeaponDamages` 不得再以 `GetCurrentWeapon()` 为唯一数据源，
    //      且「手里没武器 ⇒ 直接 return」那条早退必须消失（它就是「未手持 ⇒ 伤害 0」误导的根因）；
    //   ④ 真身光膜 + 剑气虚影的魂绑过滤 —— 原生武器不发光、剑气优先取背包魂绑件；
    //   ⑤ 硬约束 —— 零新增数据键 / JSON / cfg / ZDO / RPC。
    //
    // 为什么 HUD 豁免 toggle 要单独立锁：开关技在无手持时**关不掉**才是 bug（C 片把门放在 `TryHandleToggleOff`
    // 之后就是为了关得掉）。槽灰掉会让玩家读成「锁死了、按了也没用」，于是不敢按第二下 —— 而第二下正是关闭。
    // ============================================================================================
    [Collection("StaticRuntimeState")]
    public sealed class UnarmedHudLockTests : IDisposable
    {
        private readonly bool _origEnglish;

        public UnarmedHudLockTests()
        {
            _origEnglish = L.UseEnglish;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        // ============================================================================================
        // 一、Core 纯函数：5 布尔 32 组全真值表
        // ============================================================================================

        [Fact]
        public void TruthTable_ShouldLockForUnarmed_AllThirtyTwoCombinations()
        {
            // 位序固定（位 → 入参）：
            //   bit4 = isWeaponSoul / bit3 = hasSoulboundInInventory / bit2 = holdingSoulboundHand
            //   bit1 = blocksWhenUnarmed / bit0 = toggleActive
            // 期望值**逐行手写**，刻意不用同一个表达式反算（那样等于自证）。两条结构性质直接写在表里：
            //   · toggleActive=1 的 16 组全 false —— 开着的开关技槽永不变灰；
            //   · toggleActive=0 的 16 组**逐位等于** C 片施法门（下方另有循环对账），
            //     即 HUD 不多拦一条、不少拦一条（本片只加豁免，不改门）。
            bool[] expected =
            {
                // mask 0..7（W 递减到 0 段）
                false, false,   // mask 0（T=1 短路） / mask 1
                false, false,   // mask 2 / 3
                false, false,   // mask 4 / 5
                false, false,   // mask 6 / 7
                // mask 8..15（W=0，B=1 段）
                false, false,   // mask 8 / 9
                false, false,   // mask 10 / 11
                false, false,   // mask 12 / 13
                false, false,   // mask 14 / 15
                // mask 16..23（W=1 但 B=0：没件，不在这里灰）
                false, false,   // mask 16 / 17
                false, false,   // mask 18 / 19
                false, false,   // mask 20 / 21
                false, false,   // mask 22 / 23
                // mask 24..31（W=1 B=1）
                false, false,   // mask 24 / 25
                true, false,    // mask 26（W=1 B=1 H=0 K=1 T=0）⇒ 唯一「灰」 / mask 27（同组合但 T=1 豁免）
                false, false,   // mask 28 / 29
                false, false,   // mask 30 / 31
            };

            for (int mask = 0; mask < 32; mask++)
            {
                bool isWeaponSoul = (mask & 16) != 0;
                bool hasSoulboundInInventory = (mask & 8) != 0;
                bool holdingSoulboundHand = (mask & 4) != 0;
                bool blocksWhenUnarmed = (mask & 2) != 0;
                bool toggleActive = (mask & 1) != 0;

                bool actual = HudLockRules.ShouldLockForUnarmed(
                    isWeaponSoul, hasSoulboundInInventory, holdingSoulboundHand, blocksWhenUnarmed, toggleActive);

                Assert.True(expected[mask] == actual,
                    "真值表第 " + mask + " 组（W=" + isWeaponSoul + " B=" + hasSoulboundInInventory
                    + " H=" + holdingSoulboundHand + " K=" + blocksWhenUnarmed + " T=" + toggleActive
                    + "）期望 " + expected[mask] + " 实测 " + actual);
            }

            // 32 组里**恰好 1 组**灰：本片刻意窄 —— 只把「开着的 toggle」从门的结果里摘掉，不放宽门。
            Assert.Single(Array.FindAll(expected, b => b));

            // 逐位对账：toggleActive=0 的每一组都必须与 C 片施法门一致（防本类偷偷自写第二套判据）。
            for (int mask = 0; mask < 32; mask += 2)   // 偶数 mask ⇒ bit0(T)=0
            {
                bool isWeaponSoul = (mask & 16) != 0;
                bool hasSoulboundInInventory = (mask & 8) != 0;
                bool holdingSoulboundHand = (mask & 4) != 0;
                bool blocksWhenUnarmed = (mask & 2) != 0;

                Assert.Equal(
                    SkillCastCapabilityRules.ShouldDenyUnarmedCast(
                        isWeaponSoul, hasSoulboundInInventory, holdingSoulboundHand, blocksWhenUnarmed),
                    HudLockRules.ShouldLockForUnarmed(
                        isWeaponSoul, hasSoulboundInInventory, holdingSoulboundHand, blocksWhenUnarmed, false));
            }
        }

        [Fact]
        public void Unit_ToggleActiveNeverLocks_EvenWhenEverythingElseSaysLock()
        {
            // 最极端的「该灰」组合：器武魂 + 有件 + 没手持 + 该拦
            Assert.True(HudLockRules.ShouldLockForUnarmed(true, true, false, true, false));
            // 只把 toggle 打开 ⇒ 立刻不灰（规格 A2 原文裁决）
            Assert.False(HudLockRules.ShouldLockForUnarmed(true, true, false, true, true));
        }

        // ============================================================================================
        // 二、HUD 灰锁接线（FillNormalSlot：签名不变 + 判据同源 + 性能禁令）
        // ============================================================================================

        [Fact]
        public void Lock_FillNormalSlot_SignatureUnchanged_SixParams()
        {
            // ProbeWaveBTests 另有「6 参调用串逐字」锁；本条守的是**定义侧**：一个参数都不许加/改序，
            // 否则 HUD 与 dd_hud 探针两处调用串同时红（探针波 B 的单源装配就白做了）。
            string builder = Code("src", "HudSlotInputBuilder.cs");
            Assert.Contains(
                "internal static void FillNormalSlot(\n            HudSkillSlotInput input,\n            SoulState soul,\n"
                + "            LearnedSkill found,\n            bool soulActive,\n            float cdrPct,\n            float spirit)",
                builder);
            // 定义点唯一
            Assert.Equal(1, CountOf(builder, "internal static void FillNormalSlot("));
        }

        [Fact]
        public void Lock_FillNormalSlot_LockGoesThroughSingleCoreRule()
        {
            string builder = Code("src", "HudSlotInputBuilder.cs");
            string fill = SourceLockKit.ExtractMethodBody(builder, "internal static void FillNormalSlot(");

            // ① 原判据保留（未觉醒 / 未激活仍锁），新判据只做「或」追加
            Assert.Contains("input.IsLocked = !soul.IsAwakened || !soulActive || LockedForUnarmedHand(soul, found);", fill);
            // ② 不许在 FillNormalSlot 里另写一套能力位/手持判据（单源在 HudLockRules → 施法门）
            Assert.DoesNotContain("SoulCategory", fill);
            Assert.DoesNotContain("HasSoulbound", fill);
            Assert.DoesNotContain("BlocksWhenUnarmed", fill);

            // ③ 判据体本身走唯一路线
            string helper = SourceLockKit.ExtractMethodBody(builder, "private static bool LockedForUnarmedHand(SoulState soul, LearnedSkill found)");
            Assert.NotEmpty(helper);
            Assert.Contains("HudLockRules.ShouldLockForUnarmed(", helper);
            Assert.Contains("SkillCastCapabilityRules.BlocksWhenUnarmed(plan)", helper);
            Assert.Contains("SkillPrimitiveRunner.TryGetPlan(found, out SkillPrimitivePlan mainPlan)", helper);
            // ④ 开关态豁免：键必须与 CastSkill 一样走「换过变体之后的最终 plan」
            Assert.Contains("SkillTrueBodyVariantRegistry.Select(mainPlan, SkillTrueBodyState.IsActive(soul))", helper);
            Assert.Contains("SkillToggleRuntime.IsActive(player.GetInstanceID(), plan.SkillId)", helper);
            // ⑤ 玩家取本机（HUD 只跑本机；签名里不传 player）
            Assert.Contains("Player.m_localPlayer", helper);

            // ⑥ 手持判据必须走「含隐藏槽」那一对助手（上工作台/床/游泳/吃东西不瞬灰 —— 验收第 10 条），
            //    且**禁止**退回 GetCurrentWeapon（空手时回落 m_unarmedWeapon，爪/防具态污染读数）
            Assert.Contains("SkillSystem.IsHoldingSoulboundHand(player)", helper);
            Assert.DoesNotContain("GetCurrentWeapon", helper);
            Assert.DoesNotContain("IsHoldingSoulboundWeapon", helper);
        }

        [Fact]
        public void Lock_HudNeverUsesDefinitionLookupFind()
        {
            // 规格 P7：`SkillDefinitionLookup.Find` 每调用一次全库深拷贝 121 条定义；HUD 0.15s × 9 槽 ≈ 每秒 60 次。
            // 判据一律走计划字典（SkillPrimitiveRunner.TryGetPlan / BlocksWhenUnarmed）。
            string builder = Code("src", "HudSlotInputBuilder.cs");
            Assert.DoesNotContain("SkillDefinitionLookup", builder);
            Assert.DoesNotContain("SkillDefinitionLookup", Code("src", "DouluoHud.cs"));
            // 反向确认：判据体里确实用字典查计划
            string helper = SourceLockKit.ExtractMethodBody(builder, "private static bool LockedForUnarmedHand(SoulState soul, LearnedSkill found)");
            Assert.Contains("TryGetPlan", helper);
        }

        [Fact]
        public void Lock_HoldingWrapper_SingleDefinition_AndHiddenSlotSafe()
        {
            // 三处（HUD / 光膜 / 剑气）共用只读薄封装；施法门仍直调原助手（口径零变化）。
            string ss = Code("src", "SkillSystem.cs");
            string wrapper = SourceLockKit.ExtractMethodBody(ss, "internal static bool IsHoldingSoulboundHand(Player player)");
            Assert.NotEmpty(wrapper);
            Assert.Contains("IsHoldingSoulboundHandItem(player, FindSoulboundHandItem(player))", wrapper);
            // 定义点唯一（防有人再抄一份同名实现）
            Assert.Equal(1, CountOf(ss, "internal static bool IsHoldingSoulboundHand(Player player)"));

            // 底层那一对助手必须仍包隐藏槽（若被改成只读 m_rightItem，本封装会跟着假阴）
            string hold = SourceLockKit.ExtractMethodBody(ss,
                "private static bool IsHoldingSoulboundHandItem(Player player, ItemDrop.ItemData bound)");
            Assert.Contains("s_hiddenRightItemField", hold);
            Assert.Contains("s_hiddenLeftItemField", hold);
        }

        // ============================================================================================
        // 三、属性面板：按背包读 + 文案不再误导
        // ============================================================================================

        [Fact]
        public void Lock_PanelReadsInventory_NotOnlyCurrentWeapon()
        {
            string src = Code("src", "CraftingTabStatsView.cs");
            string body = SourceLockKit.ExtractMethodBody(src,
                "private static void ReadWeaponDamages(Player p, out float soulWeaponDmg, out float equippedWeaponDmg)");
            Assert.NotEmpty(body);

            // ① 背包扫描在场，且选源走 Core 单源
            Assert.Contains("inv.GetAllItems()", body);
            Assert.Contains("WeaponPanelDamageRules.SelectSoulWeaponDamage(s_panelWeaponSamples)", body);
            Assert.Contains("SkillSystem.IsSoulboundItem(it)", body);
            Assert.Contains("EquipDisciplineRules.IsHeldWeaponType((int)it.m_shared.m_itemType)", body);

            // ② 旧口径的两个病灶必须消失：
            //    · 「手里没武器就直接 return」⇒ 把背包里的武魂件一起丢掉（= 未手持显示 0 的根因）
            Assert.DoesNotContain("if (w == null || w.m_shared == null) return;", body);
            //    · 「只有手持件是魂绑才填武魂伤害」⇒ 唯一数据源就是手持
            Assert.DoesNotContain("equippedWeaponDmg = total;", body);

            // ③ 手持总面板口径不变（普通武器/兽爪仍显示）：GetCurrentWeapon 只用于这一项
            Assert.Contains("equippedWeaponDmg = w.m_shared.m_damages.GetTotalDamage();", body);
            // ④ 采样缓冲是复用字段（不每次刷新新分配）
            Assert.Contains("s_panelWeaponSamples.Clear();", body);
        }

        [Fact]
        public void TruthTable_PanelSoulWeaponDamage()
        {
            // 合格件 = 魂绑 **且** 手持类型；多件取最高；无件 ⇒ 0；NaN/∞ 不合格。
            Assert.Equal(0f, WeaponPanelDamageRules.SelectSoulWeaponDamage(null));
            Assert.Equal(0f, WeaponPanelDamageRules.SelectSoulWeaponDamage(new List<PanelWeaponSample>()));

            // 护甲（HandType=false）不算 —— 否则穿甲面板也会冒出「武魂武器伤害」
            Assert.Equal(0f, WeaponPanelDamageRules.SelectSoulWeaponDamage(new List<PanelWeaponSample>
            {
                new PanelWeaponSample { TotalDamage = 30f, Soulbound = true, HandType = false },
            }));

            // 非魂绑不算 —— 否则原生铁剑会被当成武魂武器
            Assert.Equal(0f, WeaponPanelDamageRules.SelectSoulWeaponDamage(new List<PanelWeaponSample>
            {
                new PanelWeaponSample { TotalDamage = 30f, Soulbound = false, HandType = true },
            }));

            // 合格件命中
            Assert.Equal(42.5f, WeaponPanelDamageRules.SelectSoulWeaponDamage(new List<PanelWeaponSample>
            {
                new PanelWeaponSample { TotalDamage = 42.5f, Soulbound = true, HandType = true },
            }));

            // 多件取最高（脏值与不合格件不参与）
            Assert.Equal(60f, WeaponPanelDamageRules.SelectSoulWeaponDamage(new List<PanelWeaponSample>
            {
                new PanelWeaponSample { TotalDamage = 12f, Soulbound = true, HandType = true },
                new PanelWeaponSample { TotalDamage = 60f, Soulbound = true, HandType = true },
                new PanelWeaponSample { TotalDamage = 999f, Soulbound = false, HandType = true },
                new PanelWeaponSample { TotalDamage = float.NaN, Soulbound = true, HandType = true },
                new PanelWeaponSample { TotalDamage = float.PositiveInfinity, Soulbound = true, HandType = true },
            }));
        }

        [Fact]
        public void PanelText_NoLongerSaysNotHoldingSoulWeapon()
        {
            var input = new CharStatsInput { Level = 20, SoulWeaponDamage = 42f, EquippedWeaponDamage = 12f };

            L.UseEnglish = false;
            var zh = CharStatsViewModel.Build(input);
            string zhLabel = null;
            string zhNote = null;
            foreach (var row in zh.DamageDetails)
            {
                if (row == null || row.Label == null || row.Label.IndexOf("武魂武器", StringComparison.Ordinal) < 0) continue;
                zhLabel = row.Label;
                zhNote = row.Note;
                break;
            }
            Assert.NotNull(zhLabel);
            Assert.NotNull(zhNote);
            Assert.Contains("背包内", zhLabel);
            Assert.Contains("背包内", zhNote);
            // 误导口径必须彻底消失（旧副标题逐字为「当前手持武魂武器」/「未手持武魂武器」）。
            // 刻意按**旧副标题原串**判，而不是粗判「未手持」二字：新文案里「（未手持也生效）」是有意
            // 告知玩家「不用拿在手上」，正是本片要传达的信息，不能被这条锁误伤。
            Assert.DoesNotContain("未手持武魂武器", zhLabel + zhNote);
            Assert.DoesNotContain("当前手持武魂武器", zhNote);

            L.UseEnglish = true;
            var en = CharStatsViewModel.Build(input);
            string enLabel = null;
            string enNote = null;
            foreach (var row in en.DamageDetails)
            {
                if (row == null || row.Label == null || row.Label.IndexOf("Soul Weapon", StringComparison.Ordinal) < 0) continue;
                enLabel = row.Label;
                enNote = row.Note;
                break;
            }
            Assert.NotNull(enLabel);
            Assert.NotNull(enNote);
            Assert.Contains("inventory", enLabel);
            Assert.Contains("inventory", enNote);
            Assert.DoesNotContain("Not holding soul weapon", enLabel + enNote);
        }

        // ============================================================================================
        // 四、真身光膜 + 剑气虚影：魂绑过滤
        // ============================================================================================

        [Fact]
        public void Lock_WeaponGlow_OnlyCollectsSoulboundHands()
        {
            string src = Code("src", "WeaponGlowFx.cs");
            string collect = SourceLockKit.ExtractMethodBody(src,
                "private static void CollectWeaponRenderers(Player player, List<Renderer> into)");
            Assert.NotEmpty(collect);

            // 两只手都必须先过魂绑判据（旧实现是无条件两行 CollectMount）
            Assert.Contains("if (IsSoulboundHandMounted(player, true)) CollectMount(vis.m_rightHand, into);", collect);
            Assert.Contains("if (IsSoulboundHandMounted(player, false)) CollectMount(vis.m_leftHand, into);", collect);
            // 反向锁：不许留下裸 CollectMount 调用行（判据被删 = 原生武器又被染色）
            Assert.DoesNotContain("\n            CollectMount(vis.m_rightHand, into);", collect);
            Assert.DoesNotContain("\n            CollectMount(vis.m_leftHand, into);", collect);

            string mounted = SourceLockKit.ExtractMethodBody(src,
                "private static bool IsSoulboundHandMounted(Player player, bool rightHand)");
            Assert.Contains("SkillSystem.IsSoulboundItem(item)", mounted);
            Assert.Contains("EquipDisciplineRules.IsHeldWeaponType((int)item.m_shared.m_itemType)", mounted);
            Assert.Contains("PatchSoulAttackGate.GetRightItem(player)", mounted);
            Assert.Contains("PatchSoulAttackGate.GetLeftItem(player)", mounted);
            Assert.DoesNotContain("GetCurrentWeapon", mounted);
        }

        [Fact]
        public void Lock_SwordVisual_PrefersSoulboundBagWeapon()
        {
            string src = Code("src", "SkillProjectiles.cs");
            // 随动记录（联机表现 C · Wave 2 批 B）：核心体迁到参数化重载（本地 4 参旧签名转发 allowLocalHeldWeapon:true）。
            string create = SourceLockKit.ExtractMethodBody(src,
                "internal static GameObject CreateSwordVisual(");
            Assert.NotEmpty(create);

            // 背包魂绑路由必须**先于**旧的手持活体克隆（留包即可 ⇒ 手上常拿普通武器，照抄就变「铁剑形状的剑气」）
            int bagAt = create.IndexOf("CloneSoulboundBagWeapon(p, root.transform, color)", StringComparison.Ordinal);
            int heldAt = create.IndexOf("p.GetCurrentWeapon()", StringComparison.Ordinal);
            Assert.True(bagAt >= 0, "CreateSwordVisual 未接背包魂绑件路由");
            Assert.True(heldAt > bagAt, "背包魂绑件路由必须在手持活体克隆之前");

            string bag = SourceLockKit.ExtractMethodBody(src,
                "private static bool CloneSoulboundBagWeapon(Player p, Transform dst, Color color)");
            Assert.Contains("SkillSystem.FindSoulboundHandItem(p)", bag);   // 取件与施法门/HUD/光膜同源
            Assert.Contains("object.ReferenceEquals(bound, p.GetCurrentWeapon())", bag);   // 正手持 ⇒ 让位旧链路
            Assert.Contains("bound.m_dropPrefab", bag);
            Assert.Contains("dd_prefab", bag);                              // prefab 解析顺序与 BaseShared 一致
            Assert.Contains("CloneRenderers(prefab.transform, dst, color, includeVfx: false)", bag);
        }

        // ============================================================================================
        // 五、硬约束：零新增协议面 / 零新数据键
        // ============================================================================================

        [Fact]
        public void Lock_NoNewProtocolOrDataKey_AddedByThisSlice()
        {
            string hudRules = Code("src", "Core", "HudLockRules.cs");
            string panelRules = Code("src", "Core", "WeaponPanelDamageRules.cs");
            foreach (string forbidden in new[]
                     {
                         "ContainsKey", "m_customData", "ZDO", "RPC", "rpc_", "ConfigEntry",
                         "dd_castgate", "dd_hudlock", "dd_panel",
                     })
            {
                Assert.DoesNotContain(forbidden, hudRules);
                Assert.DoesNotContain(forbidden, panelRules);
            }
            // 两个新 Core 文件都是纯函数（无 static 可变态），不许挂账本
            Assert.DoesNotContain("static readonly Dictionary", hudRules);
            Assert.DoesNotContain("static readonly Dictionary", panelRules);
        }

        // ============================================================================================
        // 辅助（与 tests 其它文件同范式：读源 → 剔注释 → 切方法体）
        // ============================================================================================

        private static string Code(params string[] parts)
        {
            return StripComments(ReadSource(parts));
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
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
                at = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                if (count > 10000) return count;
                at += needle.Length;
            }
        }
    }
}
