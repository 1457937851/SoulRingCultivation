using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 工单 02：状态方格阵纯格式化器（几何图标分类 / 边框分类 / 短标签 / 6 格折行坐标）
    public sealed class StatusGridFormatterTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static StatusHudEntry Entry(StatusStat stat, float value, float remaining, string sourceKey = "buff:test", bool permanent = false, string displayName = "测试")
        {
            return new StatusHudEntry
            {
                SourceKey = sourceKey,
                DisplayName = displayName,
                SourceLabel = displayName,
                Stat = stat,
                Value = value,
                Stacks = 1,
                RemainingSeconds = permanent ? float.PositiveInfinity : remaining,
                IsPermanent = permanent
            };
        }

        // ---------- 6 格折行：右对齐向左生长，超出向上折行 ----------

        [Fact]
        public void Format_Layout_RightAlignedGrowingLeft_WrapsUpAtSix()
        {
            var entries = new List<StatusHudEntry>();
            for (int i = 0; i < 12; i++)
            {
                entries.Add(Entry(StatusStat.DamagePct, 20f, 30f - i, "buff:dmg" + i));
            }
            var cells = StatusGridFormatter.Format(entries);
            Assert.Equal(12, cells.Count);

            // 第 1 格：最下行最右（原点）
            Assert.Equal(0, cells[0].Row);
            Assert.Equal(0, cells[0].Col);
            Assert.Equal(0f, cells[0].LocalX, 4);
            Assert.Equal(0f, cells[0].LocalY, 4);

            // 第 6 格：最下行最左（x 向左生长）
            Assert.Equal(0, cells[5].Row);
            Assert.Equal(5, cells[5].Col);
            Assert.Equal(-5f * StatusGridFormatter.CellStepX, cells[5].LocalX, 4);
            Assert.Equal(0f, cells[5].LocalY, 4);

            // 第 7 格：回到最右，但向上折一行
            Assert.Equal(1, cells[6].Row);
            Assert.Equal(0, cells[6].Col);
            Assert.Equal(0f, cells[6].LocalX, 4);
            Assert.Equal(StatusGridFormatter.CellStepY, cells[6].LocalY, 4);

            // 第 12 格：第二行最左
            Assert.Equal(1, cells[11].Row);
            Assert.Equal(5, cells[11].Col);
            Assert.Equal(-5f * StatusGridFormatter.CellStepX, cells[11].LocalX, 4);
            Assert.Equal(StatusGridFormatter.CellStepY, cells[11].LocalY, 4);
        }

        [Fact]
        public void Format_SixEntries_StayOnSingleRow()
        {
            var entries = new List<StatusHudEntry>();
            for (int i = 0; i < 6; i++) entries.Add(Entry(StatusStat.MoveSpeedPct, 20f, 10f, "buff:move" + i));
            var cells = StatusGridFormatter.Format(entries);
            Assert.Equal(6, cells.Count);
            for (int i = 0; i < cells.Count; i++)
            {
                Assert.Equal(0, cells[i].Row);
                Assert.Equal(i, cells[i].Col);
            }
        }

        [Fact]
        public void Format_EmptyAndNull_ReturnEmptyList()
        {
            Assert.Empty(StatusGridFormatter.Format(null));
            Assert.Empty(StatusGridFormatter.Format(new List<StatusHudEntry>()));
        }

        [Fact]
        public void Format_SkipsPermanentPassiveEntries()
        {
            var entries = new List<StatusHudEntry>
            {
                Entry(StatusStat.DamagePct, 20f, float.PositiveInfinity, "passive:perm:dmg", permanent: true),
                Entry(StatusStat.MoveSpeedPct, 15f, 8f, "buff:move"),
                Entry(StatusStat.HpRegen, 3f, float.PositiveInfinity, "passive:perm:hpregen", permanent: true)
            };
            var cells = StatusGridFormatter.Format(entries);
            Assert.Single(cells);
            Assert.Equal("buff:move", cells[0].SourceKey);
        }

        // ---------- 倒计时整数秒 ----------

        [Fact]
        public void SecondsText_CeilIntegerSeconds()
        {
            var e = Entry(StatusStat.DamagePct, 20f, 11.2f);
            Assert.Equal("12", StatusGridFormatter.SecondsTextFor(e));

            e = Entry(StatusStat.DamagePct, 20f, 10f);
            Assert.Equal("10", StatusGridFormatter.SecondsTextFor(e));
        }

        [Fact]
        public void SecondsText_EmptyForPermanent()
        {
            var e = Entry(StatusStat.DamagePct, 20f, float.PositiveInfinity, permanent: true);
            Assert.Equal("", StatusGridFormatter.SecondsTextFor(e));
        }

        // ---------- 边框分类 ----------

        [Fact]
        public void Border_DeathWard_IsDeathSeal()
        {
            var e = Entry(StatusStat.DeathWard, 1f, 8f, "deathward:test");
            Assert.Equal(GridBorderKind.DeathSeal, StatusGridFormatter.BorderFor(e));
        }

        [Fact]
        public void Border_TrueBodySource_IsTrueBody()
        {
            var e = Entry(StatusStat.DamagePct, 20f, 9f, "form:truebody:dmg");
            Assert.Equal(GridBorderKind.TrueBody, StatusGridFormatter.BorderFor(e));
        }

        [Fact]
        public void Border_NegativeMoveSpeed_IsDebuffPurple()
        {
            var e = Entry(StatusStat.MoveSpeedPct, -10f, 6f, "buff:slow");
            Assert.Equal(GridBorderKind.DebuffPurple, StatusGridFormatter.BorderFor(e));
        }

        [Fact]
        public void Border_NegativeOtherStats_IsDebuffRed()
        {
            var e = Entry(StatusStat.DamagePct, -20f, 6f, "buff:weak");
            Assert.Equal(GridBorderKind.DebuffRed, StatusGridFormatter.BorderFor(e));
        }

        [Fact]
        public void Border_PermanentBuff_IsBuffGold()
        {
            var e = Entry(StatusStat.DamagePct, 20f, float.PositiveInfinity, "buff:perm", permanent: true);
            Assert.Equal(GridBorderKind.BuffGold, StatusGridFormatter.BorderFor(e));
        }

        [Fact]
        public void Border_TimedBuff_IsBuffGreen()
        {
            var e = Entry(StatusStat.DamagePct, 20f, 9f, "buff:dmg");
            Assert.Equal(GridBorderKind.BuffGreen, StatusGridFormatter.BorderFor(e));
        }

        // ---------- 极简数值短标签 ----------

        // 2026-12-16 定稿（HUD buff 图标改造，spec §1）：方向交给右上角 ↑/↓ 箭头 ⇒ 文字不带 +/-、数值取绝对值；
        // 百分比属性补「%」、定值属性不加 %（本条含 23 个百分比 + 6 个定值样本，全量 54 个见 BuffIconsTests）。
        [Theory]
        [InlineData(StatusStat.DamagePct, 20f, "攻20%")]
        [InlineData(StatusStat.CooldownPct, 20f, "CD20%")]
        [InlineData(StatusStat.ShieldHP, 320f, "盾320")]
        [InlineData(StatusStat.MoveSpeedPct, -10f, "移10%")]
        [InlineData(StatusStat.AttackSpeedPct, 10f, "速10%")]
        [InlineData(StatusStat.CritChancePct, 50f, "暴50%")]
        [InlineData(StatusStat.CritDamagePct, 50f, "爆50%")]
        [InlineData(StatusStat.ArmorPct, 20f, "防20%")]
        [InlineData(StatusStat.PhysResPct, 5f, "物5%")]
        [InlineData(StatusStat.ResAllPct, 15f, "抗15%")]
        [InlineData(StatusStat.FireResPct, 5f, "火5%")]
        [InlineData(StatusStat.FrostResPct, 5f, "冰5%")]
        [InlineData(StatusStat.LightningResPct, 5f, "雷5%")]
        [InlineData(StatusStat.PoisonResPct, 5f, "毒5%")]
        [InlineData(StatusStat.LifestealPct, 30f, "吸30%")]
        [InlineData(StatusStat.SpiritMaxFlat, 20f, "魂20")]
        [InlineData(StatusStat.NextAttackPct, 20f, "强20%")]
        [InlineData(StatusStat.BlockValueFlat, 500f, "挡500")]
        [InlineData(StatusStat.BlockReducePct, 20f, "格减20%")]
        [InlineData(StatusStat.StaminaCostPct, -15f, "耗15%")]
        [InlineData(StatusStat.SpiritCostPct, 50f, "节魂50%")]
        [InlineData(StatusStat.CarryWeight, 20f, "负20")]
        [InlineData(StatusStat.MaxHpPct, 20f, "血20%")]
        // m8-flatmitigation：固定减伤是定值点数，用「固减」与 DamageTakenPct 的「减伤」区分
        [InlineData(StatusStat.DamageTakenFlat, 18f, "固减18")]
        public void Label_MapsStatsToCompactTags(StatusStat stat, float value, string expected)
        {
            var e = Entry(stat, value, 9f);
            Assert.Equal(expected, StatusGridFormatter.LabelFor(e));
        }

        // 2026-12-16 定稿（spec §1）：负值取绝对值（方向交出箭头）——原「攻-13 / 防-20」类带符号字面统一去号；
        // 百分比补 %（硬13% / 血速30%），定值不加 %（防20 / 回5）。
        [Theory]
        [InlineData(StatusStat.DamagePct, -13f, "攻13%")]
        [InlineData(StatusStat.ArmorFlat, -20f, "防20")]
        [InlineData(StatusStat.MaxHpFlat, 320f, "血320")]
        [InlineData(StatusStat.SpiritRegen, 20f, "魂回20")]
        [InlineData(StatusStat.StaminaRegen, 20f, "体回20")]
        [InlineData(StatusStat.StaggerPct, -13f, "硬13%")]
        [InlineData(StatusStat.KnockbackPct, -13f, "退13%")]
        [InlineData(StatusStat.AffinityGainPct, 15f, "契15%")]
        [InlineData(StatusStat.FallDmgReducePct, -20f, "坠20%")]
        [InlineData(StatusStat.BuildCostScalePct, -20f, "省20%")]
        [InlineData(StatusStat.SwimSpeedPct, 13f, "泳13%")]
        [InlineData(StatusStat.HpRegen, 5f, "回5")]
        [InlineData(StatusStat.StaminaMax, 20f, "体20")]
        [InlineData(StatusStat.ElemResPct, 15f, "元15%")]
        // 工单 07：新增 rested 式乘率恢复两维的紧凑标签显式断言（纸老虎守护盲区补齐）
        [InlineData(StatusStat.HpRegenPct, 30f, "血速30%")]
        [InlineData(StatusStat.SpiritRegenPct, 30f, "魂速30%")]
        public void Label_MapsRemainingStatsToCompactTags(StatusStat stat, float value, string expected)
        {
            var e = Entry(stat, value, 9f);
            Assert.Equal(expected, StatusGridFormatter.LabelFor(e));
        }

        [Fact]
        public void Label_AllStatsStayWithinFiveChars_ForTypicalPositiveValues()
        {
            // 2026-12-16 定稿（spec §1）：11 个两字前缀 + 「%」变 5 字符（格减/血速/魂速/攻耗/节魂/减伤/反伤/转盾/射隔/矿重/CD，不缩字），
            // 故上限由 ≤4 放宽到 ≤5。负值改取绝对值（不再带符号多占 1 格），同量级下仍 ≤5。
            foreach (StatusStat stat in Enum.GetValues(typeof(StatusStat)))
            {
                var e = Entry(stat, 20f, 9f);
                string label = StatusGridFormatter.LabelFor(e);
                Assert.True(label.Length <= 5, $"标签超长: {stat} -> '{label}' ({label.Length} 字符)");
                e = Entry(stat, -20f, 9f);
                string negLabel = StatusGridFormatter.LabelFor(e);
                Assert.True(negLabel.Length <= 5, $"负值标签超长: {stat} -> '{negLabel}' ({negLabel.Length} 字符)");
            }
        }

        [Fact]
        public void Label_SoulGrowthLv100AnchorsStayWithinFourChars()
        {
            // N3：点数池下体力上限是「百位定值」（器武魂近战 Lv100 体126），旧 Signed("体") 会输出 体+126 = 5 字符。
            // 本用例钉住 Lv100 锚点量级下六个定值维的标签宽度与字面值（体126 / 血210 / 魂84 / 防75 / 挡240 / 固减18）。
            // m8-shieldparry：格挡兑换率 8→40 ⇒ 盾模板 Lv100 格挡量级百位（当时 +240；m8-flatmitigation 后为弹反盾 200 / 无弹反盾 184.6）；
            // 「挡240」仍为 4 字符，四字上限不变（本锚点只验宽度量级，不验具体模板值）。
            var anchors = new[]
            {
                new { Stat = StatusStat.StaminaMax, Value = 126f, Expected = "体126" },
                new { Stat = StatusStat.MaxHpFlat, Value = 210f, Expected = "血210" },
                new { Stat = StatusStat.SpiritMaxFlat, Value = 84f, Expected = "魂84" },
                new { Stat = StatusStat.ArmorFlat, Value = 75f, Expected = "防75" },
                new { Stat = StatusStat.BlockValueFlat, Value = 240f, Expected = "挡240" },
                // m8-flatmitigation：甲类 Lv100 固定减伤 18（固减18 仍为 4 字符）
                new { Stat = StatusStat.DamageTakenFlat, Value = 18f, Expected = "固减18" }
            };

            foreach (var a in anchors)
            {
                string label = StatusGridFormatter.LabelFor(Entry(a.Stat, a.Value, 9f));
                Assert.Equal(a.Expected, label);
                Assert.True(label.Length <= 4, $"Lv100 锚点标签超长: {a.Stat} -> '{label}' ({label.Length} 字符)");
            }

            // 对照：两字/三字锚点不超四字；2026-12-16 定稿（spec §1）文字去 +/- 取绝对值（方向交箭头）⇒ 负值与正值同形
            Assert.Equal("体98", StatusGridFormatter.LabelFor(Entry(StatusStat.StaminaMax, 98f, 9f)));
            Assert.Equal("体126", StatusGridFormatter.LabelFor(Entry(StatusStat.StaminaMax, -126f, 9f)));
        }

        [Fact]
        public void Label_ReadyTypeStats_UseFixedText()
        {
            Assert.Equal("招架", StatusGridFormatter.LabelFor(Entry(StatusStat.Parry, 1f, 5f)));
            Assert.Equal("反击", StatusGridFormatter.LabelFor(Entry(StatusStat.CounterAttack, 1f, 5f)));
            Assert.Equal("护印", StatusGridFormatter.LabelFor(Entry(StatusStat.DeathWard, 1f, 8f)));
        }

        // ---------- 几何图标分类 ----------

        [Theory]
        // r30：语义化图标（每类一个形状）
        [InlineData(StatusStat.DamagePct, GridIconKind.Dmg)]
        [InlineData(StatusStat.CritChancePct, GridIconKind.Crit)]
        [InlineData(StatusStat.CritDamagePct, GridIconKind.CritDmg)]
        [InlineData(StatusStat.AttackSpeedPct, GridIconKind.AtkSpeed)]
        [InlineData(StatusStat.ArmorPct, GridIconKind.Armor)]
        [InlineData(StatusStat.BlockValueFlat, GridIconKind.Block)]
        [InlineData(StatusStat.PhysResPct, GridIconKind.PhysRes)]
        [InlineData(StatusStat.ElemResPct, GridIconKind.ElemRes)]
        [InlineData(StatusStat.ResAllPct, GridIconKind.ResAll)]
        [InlineData(StatusStat.ShieldHP, GridIconKind.Shield)]
        [InlineData(StatusStat.FireResPct, GridIconKind.ElemRes)]
        [InlineData(StatusStat.MaxHpPct, GridIconKind.Heart)]
        [InlineData(StatusStat.LifestealPct, GridIconKind.Lifesteal)]
        [InlineData(StatusStat.CooldownPct, GridIconKind.Cdr)]
        [InlineData(StatusStat.MoveSpeedPct, GridIconKind.Move)]
        [InlineData(StatusStat.DeathWard, GridIconKind.Seal)]
        public void Icon_MapsStatsToGeometryKinds(StatusStat stat, GridIconKind expected)
        {
            Assert.Equal(expected, StatusGridFormatter.IconFor(stat));
        }

        // ---------- r30：边框六色口径（HUD 侧常量锁，防回退） ----------

        [Fact]
        public void HudBorderColors_SixSemantics_TrueBodyBlue_DeathSealWhite()
        {
            string hud = File.ReadAllText(Path.Combine(RepoRoot(), "src", "DouluoHud.cs")).Replace("\r\n", "\n");
            Assert.Contains("case GridBorderKind.TrueBody: return new Color(0.35f, 0.60f, 1f, 0.95f);", hud);
            Assert.Contains("default: return new Color(0.95f, 0.95f, 0.95f, 0.95f); // DeathSeal", hud);
            Assert.Contains("case GridBorderKind.BuffGold: return new Color(0.96f, 0.80f, 0.35f, 0.95f);", hud);
            Assert.Contains("case GridBorderKind.BuffGreen: return new Color(0.40f, 0.88f, 0.45f, 0.95f);", hud);
            Assert.Contains("case GridBorderKind.DebuffRed: return new Color(0.96f, 0.30f, 0.25f, 0.95f);", hud);
            Assert.Contains("case GridBorderKind.DebuffPurple: return new Color(0.72f, 0.42f, 0.96f, 0.95f);", hud);
        }

        // ---------- r30：语义图标着色表 + 18 类形状齐备 ----------

        [Fact]
        public void HudIconTintsAndShapes_CoverAllSemanticKinds()
        {
            // r32：着色表搬进 Core 注册表（IconRegistry.KindTints），DdUiKit 侧只做 RGBA→Color 转换。
            string hud = File.ReadAllText(Path.Combine(RepoRoot(), "src", "DouluoHud.cs")).Replace("\r\n", "\n");
            string[] kinds = { "Dmg", "Crit", "CritDmg", "AtkSpeed", "Armor", "Block", "PhysRes", "ElemRes", "ResAll",
                               "Move", "Lifesteal", "Cdr", "SelfSpeed", "Slow", "SwordField", "Debuff", "Food", "Elixir", "Unknown" };
            for (int i = 0; i < kinds.Length; i++)
            {
                Assert.NotEqual(0xFFFFFFFFu, IconRegistry.TintOf((GridIconKind)Enum.Parse(typeof(GridIconKind), kinds[i])));
                Assert.Contains("case GridIconKind." + kinds[i] + ":", hud);   // 形状分支仍在 UGUI 侧
            }
            Assert.Contains("private static Vector2[] BurstPoly(", hud);
            Assert.Contains("Color tint = GridIconTint(c.Icon);", hud);
            Assert.Contains("uint rgba = IconRegistry.TintOf(kind);", hud);
        }

        // ---------- r31：状态效果（SE_Dd*）白名单与追加顺序 ----------

        [Theory]
        [InlineData("SE_DdSelfSpeed", GridIconKind.SelfSpeed, GridBorderKind.BuffGreen, "加速")]
        [InlineData("SE_DdSlow", GridIconKind.Slow, GridBorderKind.DebuffPurple, "减速")]
        [InlineData("SE_DdSwordField", GridIconKind.SwordField, GridBorderKind.DebuffPurple, "剑域")]
        [InlineData("SE_DdDebuff", GridIconKind.Debuff, GridBorderKind.DebuffRed, "减益")]
        // 2026-12-16（spec §2）：SE_DdFood 是限时食物 buff，原 Border=BuffGold（金=永久语义冲突）⇒ 改 BuffGreen
        [InlineData("SE_DdFood", GridIconKind.Food, GridBorderKind.BuffGreen, "食物")]
        [InlineData("SE_DdFood_Elixir", GridIconKind.Elixir, GridBorderKind.BuffGreen, "药剂")]
        public void StatusEffect_Whitelist_MapsToIconBorderLabel(string name, GridIconKind icon, GridBorderKind border, string label)
        {
            GridIconKind gotIcon; GridBorderKind gotBorder; string gotLabel;
            Assert.True(StatusGridFormatter.TryMapStatusEffect(name, out gotIcon, out gotBorder, out gotLabel));
            Assert.Equal(icon, gotIcon);
            Assert.Equal(border, gotBorder);
            Assert.Equal(label, gotLabel);
        }

        [Theory]
        [InlineData("Rested")]
        [InlineData("Wet")]
        [InlineData("")]
        public void StatusEffect_NonWhitelist_IsIgnored(string name)
        {
            GridIconKind icon; GridBorderKind border; string label;
            Assert.False(StatusGridFormatter.TryMapStatusEffect(name, out icon, out border, out label));
        }

        [Fact]
        public void AppendStatusEffectCells_AppendsAfterStatCells_AndSortsByRemainingDesc()
        {
            var cells = StatusGridFormatter.Format(new List<StatusHudEntry> { Entry(StatusStat.DamagePct, 20f, 30f) });
            Assert.Single(cells);
            var input = new List<StatusGridFormatter.StatusEffectHudInput>
            {
                new StatusGridFormatter.StatusEffectHudInput { Name = "SE_DdSlow", RemainingSeconds = 5f },
                new StatusGridFormatter.StatusEffectHudInput { Name = "Rested", RemainingSeconds = 999f },   // 白名单外
                new StatusGridFormatter.StatusEffectHudInput { Name = "SE_DdSelfSpeed", RemainingSeconds = 40f },
            };
            StatusGridFormatter.AppendStatusEffectCells(cells, input);
            Assert.Equal(3, cells.Count);                       // 属性格 + 2 个 SE（Rested 被过滤）
            Assert.Equal("buff:test", cells[0].SourceKey);       // 属性格在前
            Assert.Equal("se:SE_DdSelfSpeed", cells[1].SourceKey); // 剩余秒降序：40 在前
            Assert.Equal("se:SE_DdSlow", cells[2].SourceKey);
            Assert.Equal("40", cells[1].SecondsText);
            Assert.Equal(GridBorderKind.BuffGreen, cells[1].Border);
            Assert.Equal(GridBorderKind.DebuffPurple, cells[2].Border);
            Assert.Equal(1, cells[1].Col);                       // 第 2 格 → 同行第 2 列（6 格/行）
            Assert.Equal(0, cells[1].Row);
        }

        // ---------- r32：图标注册表（数据驱动 + 未登记兜底） ----------

        [Fact]
        public void IconRegistry_KnownStatKeys_HitAndKeepR30Mapping()
        {
            IconEntry e;
            Assert.True(IconRegistry.TryGetStat("DamagePct", out e));
            Assert.Equal(GridIconKind.Dmg, e.Kind);
            Assert.Equal("攻", e.Label);
            Assert.True(IconRegistry.TryGetStat("ResAllPct", out e));
            Assert.Equal(GridIconKind.ResAll, e.Kind);
            Assert.True(IconRegistry.TryGetStat("CooldownPct", out e));
            Assert.Equal(GridIconKind.Cdr, e.Kind);
            Assert.True(IconRegistry.TryGetStat("MoveSpeedPct", out e));
            Assert.Equal(GridIconKind.Move, e.Kind);
            Assert.True(IconRegistry.TryGetStat("LifestealPct", out e));
            Assert.Equal(GridIconKind.Lifesteal, e.Kind);
        }

        [Fact]
        public void IconRegistry_UnknownStat_FallsBackToQuestionMark()
        {
            IconEntry e;
            Assert.False(IconRegistry.TryGetStat("ThisStatDoesNotExist", out e));
            Assert.Null(e);
            Assert.Equal(GridIconKind.Unknown, IconRegistry.Unknown.Kind);
            Assert.Equal("未登记", IconRegistry.Unknown.Label);
            Assert.Equal(0xC8CCD4FFu, IconRegistry.TintOf(GridIconKind.Unknown));   // 银色问号
        }

        [Fact]
        public void IconRegistry_StatusEffect_PrefixFallback_AndVanillaFiltered()
        {
            IconEntry e;
            // 登记过的 6 类命中
            Assert.True(IconRegistry.TryGetStatusEffect("SE_DdSelfSpeed", out e));
            Assert.Equal(GridIconKind.SelfSpeed, e.Kind);
            // 未登记但属于我们自己的 SE_Dd 前缀 ⇒ 问号兜底（不静默消失）
            Assert.True(IconRegistry.TryGetStatusEffect("SE_DdUnknownThing", out e));
            Assert.Equal(GridIconKind.Unknown, e.Kind);
            // SE_DdFood_ 家族 ⇒ 药剂族
            Assert.True(IconRegistry.TryGetStatusEffect("SE_DdFood_MeadElixir", out e));
            Assert.Equal(GridIconKind.Elixir, e.Kind);
            // 原版 SE ⇒ 不显示
            Assert.False(IconRegistry.TryGetStatusEffect("Rested", out e));
            Assert.False(IconRegistry.TryGetStatusEffect("Wet", out e));
        }

        [Fact]
        public void TryMapStatusEffect_UnregisteredDd_ShowsUnknown_OthersHidden()
        {
            GridIconKind icon; GridBorderKind border; string label;
            Assert.True(StatusGridFormatter.TryMapStatusEffect("SE_DdBrandNew", out icon, out border, out label));
            Assert.Equal(GridIconKind.Unknown, icon);
            Assert.Equal("未登记", label);
            Assert.False(StatusGridFormatter.TryMapStatusEffect("Rested", out icon, out border, out label));
        }

        [Fact]
        public void IconRegistry_TintTable_CoversAllSemanticKinds()
        {
            Assert.Equal(0xF24C47FFu, IconRegistry.TintOf(GridIconKind.Dmg));
            Assert.Equal(0xFFD940FFu, IconRegistry.TintOf(GridIconKind.Crit));
            Assert.Equal(0xCCD4E0FFu, IconRegistry.TintOf(GridIconKind.Armor));
            Assert.Equal(0x73E673FFu, IconRegistry.TintOf(GridIconKind.Move));
            Assert.Equal(0xFFFFFFFFu, IconRegistry.TintOf(GridIconKind.Sword));   // 旧形状未登记 ⇒ 白
        }
        // ---------- 坐标常量自洽 ----------

        [Fact]
        public void GridConstants_AreSelfConsistent()
        {
            Assert.Equal(6, StatusGridFormatter.MaxCols);
            Assert.Equal(34f, StatusGridFormatter.CellSize);
            Assert.Equal(4f, StatusGridFormatter.Gap);
            Assert.Equal(38f, StatusGridFormatter.CellStepX);
            // 6 列总宽 = 6*34 + 5*4 = 224px，仍窄于 9 槽技能栏，右对齐向左生长不越界
            Assert.Equal(224f, StatusGridFormatter.MaxCols * StatusGridFormatter.CellSize + (StatusGridFormatter.MaxCols - 1) * StatusGridFormatter.Gap);
            Assert.True(StatusGridFormatter.CellStepX > StatusGridFormatter.CellSize);
            Assert.True(StatusGridFormatter.CellStepY > StatusGridFormatter.CellStepX, "纵向步长必须容纳格下短标签高度");
        }

        [Fact]
        public void Format_CellCarriesIconBorderLabelAndSeconds()
        {
            var entries = new List<StatusHudEntry>
            {
                Entry(StatusStat.ShieldHP, 320f, 12.3f, "shield:test")
            };
            var cells = StatusGridFormatter.Format(entries);
            var cell = Assert.Single(cells);
            Assert.Equal(GridIconKind.Shield, cell.Icon);
            Assert.Equal("buff_shield_hp", cell.PngKey);
            Assert.Equal(GridBorderKind.BuffGreen, cell.Border);
            Assert.Equal("盾320", cell.Label);
            Assert.Equal("13", cell.SecondsText);
        }

        // ---------- M5-05 切片 B：图标灰 + form:weak: 独立前缀 ----------

        [Fact]
        public void Format_IconDim_TrueForNegativeValues()
        {
            var entries = new List<StatusHudEntry>
            {
                Entry(StatusStat.MoveSpeedPct, -40f, 8f, "form:weak:move"),
                Entry(StatusStat.ArmorPct, -30f, 8f, "form:weak:armor")
            };
            var cells = StatusGridFormatter.Format(entries);
            Assert.Equal(2, cells.Count);
            Assert.True(cells[0].IconDim);
            Assert.True(cells[1].IconDim);
        }

        [Fact]
        public void Format_IconDim_FalseForPositiveValues()
        {
            var entries = new List<StatusHudEntry>
            {
                Entry(StatusStat.DamagePct, 20f, 9f, "buff:dmg"),
                Entry(StatusStat.MoveSpeedPct, 15f, 8f, "buff:move")
            };
            var cells = StatusGridFormatter.Format(entries);
            Assert.Equal(2, cells.Count);
            Assert.False(cells[0].IconDim);
            Assert.False(cells[1].IconDim);
        }

        [Fact]
        public void Border_WeakPrefix_NegativeIsDebuffNotTrueBody()
        {
            // form:weak: 独立前缀不落入 form:truebody: 橙框判定（recon C：前缀判定先于负值判定）
            var move = Entry(StatusStat.MoveSpeedPct, -40f, 8f, "form:weak:move");
            var armor = Entry(StatusStat.ArmorPct, -30f, 8f, "form:weak:armor");
            Assert.Equal(GridBorderKind.DebuffPurple, StatusGridFormatter.BorderFor(move));
            Assert.Equal(GridBorderKind.DebuffRed, StatusGridFormatter.BorderFor(armor));
            Assert.NotEqual(GridBorderKind.TrueBody, StatusGridFormatter.BorderFor(move));
            Assert.NotEqual(GridBorderKind.TrueBody, StatusGridFormatter.BorderFor(armor));
        }

        // ---------- M5-07 S3：真身 form:truebody:* 多键聚合为 1 格 ----------

        [Fact]
        public void Format_TrueBodyMultipleKeys_AggregateIntoSingleCell()
        {
            var entries = new List<StatusHudEntry>
            {
                Entry(StatusStat.DamagePct, 60f, 12f, "form:truebody:dmg"),
                Entry(StatusStat.MaxHpPct, 50f, 20f, "form:truebody:hp"),
                Entry(StatusStat.MoveSpeedPct, 30f, 9f, "form:truebody:move"),
                Entry(StatusStat.KnockbackImmune, 1f, 18f, "form:truebody:kbimm")
            };
            var cells = StatusGridFormatter.Format(entries);
            var cell = Assert.Single(cells);
            Assert.Equal(GridBorderKind.TrueBody, cell.Border);
            Assert.Equal("真身", cell.Label);
            Assert.False(cell.IconDim);
            // Stat/图标取第一条（r30：dmg → Dmg 小剑），剩余秒取最大（20）
            Assert.Equal(GridIconKind.Dmg, cell.Icon);
            Assert.Equal("20", cell.SecondsText);
            Assert.Equal("form:truebody:dmg", cell.SourceKey);
            Assert.Equal(0, cell.Row);
            Assert.Equal(0, cell.Col);
        }

        [Fact]
        public void Format_TrueBodySingleKey_StillOneCell()
        {
            var entries = new List<StatusHudEntry>
            {
                Entry(StatusStat.DamagePct, 60f, 12f, "form:truebody:dmg")
            };
            var cells = StatusGridFormatter.Format(entries);
            var cell = Assert.Single(cells);
            Assert.Equal(GridBorderKind.TrueBody, cell.Border);
            Assert.Equal("真身", cell.Label);
            Assert.Equal("12", cell.SecondsText);
        }

        [Fact]
        public void Format_TrueBodyAggregate_KeepsPositionAmongOtherCells()
        {
            var entries = new List<StatusHudEntry>
            {
                Entry(StatusStat.DeathWard, 1f, 8f, "deathward:test"),
                Entry(StatusStat.DamagePct, 60f, 12f, "form:truebody:dmg"),
                Entry(StatusStat.MaxHpPct, 50f, 20f, "form:truebody:hp"),
                Entry(StatusStat.ArmorPct, 20f, 5f, "buff:armor")
            };
            var cells = StatusGridFormatter.Format(entries);
            // 死亡护印、真身聚合、护甲 → 3 格；真身插回原位置（index 1）
            Assert.Equal(3, cells.Count);
            Assert.Equal("deathward:test", cells[0].SourceKey);
            Assert.Equal(GridBorderKind.TrueBody, cells[1].Border);
            Assert.Equal("buff:armor", cells[2].SourceKey);
            // 布局仍右对齐向左生长、单行不折
            Assert.Equal(0, cells[0].Row);
            Assert.Equal(0, cells[0].Col);
            Assert.Equal(0, cells[1].Row);
            Assert.Equal(1, cells[1].Col);
            Assert.Equal(0, cells[2].Row);
            Assert.Equal(2, cells[2].Col);
        }

        [Fact]
        public void Format_WeakPrefix_NotAggregated()
        {
            // form:weak: 虚弱格不聚合：两键照旧独立显示
            var entries = new List<StatusHudEntry>
            {
                Entry(StatusStat.MoveSpeedPct, -40f, 8f, "form:weak:move"),
                Entry(StatusStat.ArmorPct, -30f, 8f, "form:weak:armor")
            };
            var cells = StatusGridFormatter.Format(entries);
            Assert.Equal(2, cells.Count);
            Assert.Equal("form:weak:move", cells[0].SourceKey);
            Assert.Equal("form:weak:armor", cells[1].SourceKey);
            Assert.True(cells[0].IconDim);
            Assert.True(cells[1].IconDim);
            Assert.NotEqual(GridBorderKind.TrueBody, cells[0].Border);
            Assert.NotEqual(GridBorderKind.TrueBody, cells[1].Border);
        }

        // ---------- M5-05 切片 E：虚弱特殊机制灰格图标 ----------

        [Fact]
        public void AppendMechanicCells_Venom_AppendsStunAndRevealGrayCells()
        {
            var cells = new List<StatusGridCell>();
            StatusGridFormatter.AppendMechanicCells(cells, WeaknessMechanic.Stun | WeaknessMechanic.Reveal, 5.7f);
            Assert.Equal(2, cells.Count);
            Assert.Equal(GridIconKind.Bolt, cells[0].Icon);
            Assert.Equal("眩晕", cells[0].Label);
            Assert.Equal(GridIconKind.Skull, cells[1].Icon);
            Assert.Equal("显形", cells[1].Label);
            foreach (var c in cells)
            {
                Assert.True(c.IconDim);
                Assert.Equal(GridBorderKind.DebuffRed, c.Border);
                Assert.Equal("6", c.SecondsText);
            }
        }

        [Fact]
        public void AppendMechanicCells_OverheatMoveLock_MapIconsAndLabels()
        {
            var cells = new List<StatusGridCell>();
            StatusGridFormatter.AppendMechanicCells(cells, WeaknessMechanic.Overheat | WeaknessMechanic.MoveLock, 1.0f);
            Assert.Equal(2, cells.Count);
            Assert.Equal(GridIconKind.Flame, cells[0].Icon);
            Assert.Equal("过热", cells[0].Label);
            Assert.Equal(GridIconKind.Link, cells[1].Icon);
            Assert.Equal("移锁", cells[1].Label);
        }

        [Fact]
        public void AppendMechanicCells_NoneOrNull_NoOp()
        {
            var cells = new List<StatusGridCell>();
            StatusGridFormatter.AppendMechanicCells(cells, WeaknessMechanic.None, 5f);
            Assert.Empty(cells);
            StatusGridFormatter.AppendMechanicCells(null, WeaknessMechanic.Stun, 5f);
            Assert.Empty(cells);
        }
    }
}
