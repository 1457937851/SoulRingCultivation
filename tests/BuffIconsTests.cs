using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 2026-12-16 HUD buff 图标改造（spec-buff-icons-2026-12-16.md）离线锁：
    //   · 71 键真源 / PNG 落盘 / 属性·SE·机制 → PngKey 映射 / 8 对同义属性共用同图（尘拍板不拆）
    //   · 状态格文字标签新规则（去 +/-、35 个百分比加 %、14 个定值不加 %、无数字标签不变、上限 ≤5）
    //   · DouluoHud 状态格新路径源码锁（PNG 白剪影优先 + 旧回退、底色、箭头、金框加粗）
    public sealed class BuffIconsTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadHud()
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), "src", "DouluoHud.cs")).Replace("\r\n", "\n");
        }

        private static StatusHudEntry Entry(StatusStat stat, float value, string sourceKey = "buff:test")
        {
            return new StatusHudEntry
            {
                SourceKey = sourceKey,
                DisplayName = "测试",
                SourceLabel = "测试",
                Stat = stat,
                Value = value,
                Stacks = 1,
                RemainingSeconds = 9f,
                IsPermanent = false
            };
        }

        // ---------------------------------------------------------------- 1. 文字标签全量金表

        // 53 个数字维（+ DamageConvertType 元素编码维单测 = 54 个 StatusStat 全覆盖）。
        // 值 20 与 -20 输出同形（去符号取绝对值，方向交右上角箭头）。
        private static readonly Dictionary<StatusStat, string> ExpectedLabelsAt20 = new Dictionary<StatusStat, string>
        {
            { StatusStat.DamagePct, "攻20%" },
            { StatusStat.CritChancePct, "暴20%" },
            { StatusStat.CritDamagePct, "爆20%" },
            { StatusStat.AttackSpeedPct, "速20%" },
            { StatusStat.MoveSpeedPct, "移20%" },
            { StatusStat.ArmorPct, "防20%" },
            { StatusStat.ArmorFlat, "防20" },
            { StatusStat.BlockValueFlat, "挡20" },
            { StatusStat.BlockReducePct, "格减20%" },
            { StatusStat.PhysResPct, "物20%" },
            { StatusStat.ElemResPct, "元20%" },
            { StatusStat.ResAllPct, "抗20%" },
            { StatusStat.FireResPct, "火20%" },
            { StatusStat.FrostResPct, "冰20%" },
            { StatusStat.LightningResPct, "雷20%" },
            { StatusStat.PoisonResPct, "毒20%" },
            { StatusStat.ShieldHP, "盾20" },
            { StatusStat.DamageTakenPct, "减伤20%" },
            { StatusStat.ReflectPct, "反伤20%" },
            { StatusStat.MaxHpPct, "血20%" },
            { StatusStat.MaxHpFlat, "血20" },
            { StatusStat.HpRegen, "回20" },
            { StatusStat.HpRegenPct, "血速20%" },
            { StatusStat.LifestealPct, "吸20%" },
            { StatusStat.CooldownPct, "CD20%" },
            { StatusStat.StaminaCostPct, "耗20%" },
            { StatusStat.AttackStaminaCostPct, "攻耗20%" },
            { StatusStat.SpiritCostPct, "节魂20%" },
            { StatusStat.StaggerPct, "硬20%" },
            { StatusStat.SwimSpeedPct, "泳20%" },
            { StatusStat.CarryWeight, "负20" },
            { StatusStat.OreWeightPct, "矿重20%" },
            { StatusStat.KnockbackPct, "退20%" },
            { StatusStat.KnockbackImmune, "免退" },
            { StatusStat.FallDmgReducePct, "坠20%" },
            { StatusStat.BuildCostScalePct, "省20%" },
            { StatusStat.DeathWard, "护印" },
            { StatusStat.HitImmune, "免伤20" },
            { StatusStat.SpiritMaxFlat, "魂20" },
            { StatusStat.SpiritRegen, "魂回20" },
            { StatusStat.SpiritRegenPct, "魂速20%" },
            { StatusStat.StaminaMax, "体20" },
            { StatusStat.StaminaRegen, "体回20" },
            { StatusStat.StaminaRegenFlat, "体补20" },
            { StatusStat.AffinityGainPct, "契20%" },
            { StatusStat.Parry, "招架" },
            { StatusStat.CounterAttack, "反击" },
            { StatusStat.DamageTakenFlat, "固减20" },
            { StatusStat.LifeShieldPct, "转盾20%" },
            { StatusStat.AttackIntervalPct, "射隔20%" },
            { StatusStat.BlockStun, "盾晕20" },
            { StatusStat.DamageConvertPct, "转20%" },
            { StatusStat.NextAttackPct, "强20%" },
        };

        // spec §1「百分比 35 个」逐名清单（与金表独立列，防金表本身漏改 %）。
        private static readonly StatusStat[] PercentStats =
        {
            StatusStat.DamagePct, StatusStat.CritChancePct, StatusStat.CritDamagePct, StatusStat.AttackSpeedPct,
            StatusStat.MoveSpeedPct, StatusStat.ArmorPct, StatusStat.BlockReducePct, StatusStat.PhysResPct,
            StatusStat.ElemResPct, StatusStat.ResAllPct, StatusStat.FireResPct, StatusStat.FrostResPct,
            StatusStat.LightningResPct, StatusStat.PoisonResPct, StatusStat.LifestealPct, StatusStat.MaxHpPct,
            StatusStat.HpRegenPct, StatusStat.SpiritRegenPct, StatusStat.StaminaCostPct, StatusStat.AttackStaminaCostPct,
            StatusStat.SpiritCostPct, StatusStat.DamageTakenPct, StatusStat.ReflectPct, StatusStat.SwimSpeedPct,
            StatusStat.StaggerPct, StatusStat.KnockbackPct, StatusStat.AffinityGainPct, StatusStat.FallDmgReducePct,
            StatusStat.BuildCostScalePct, StatusStat.CooldownPct, StatusStat.NextAttackPct, StatusStat.LifeShieldPct,
            StatusStat.AttackIntervalPct, StatusStat.OreWeightPct, StatusStat.DamageConvertPct,
        };

        // spec §1「定值 14 个」逐名清单。
        private static readonly StatusStat[] FlatStats =
        {
            StatusStat.ArmorFlat, StatusStat.BlockValueFlat, StatusStat.MaxHpFlat, StatusStat.HpRegen,
            StatusStat.SpiritMaxFlat, StatusStat.SpiritRegen, StatusStat.StaminaMax, StatusStat.StaminaRegen,
            StatusStat.StaminaRegenFlat, StatusStat.CarryWeight, StatusStat.ShieldHP, StatusStat.DamageTakenFlat,
            StatusStat.BlockStun, StatusStat.HitImmune,
        };

        [Fact]
        public void Label_FullTable_NoSign_PctGetsPercent_FlatDoesNot()
        {
            Assert.Equal(35, PercentStats.Length);
            Assert.Equal(14, FlatStats.Length);
            Assert.Equal(Enum.GetValues(typeof(StatusStat)).Length, ExpectedLabelsAt20.Count + 1);   // +1 = DamageConvertType

            foreach (var kv in ExpectedLabelsAt20)
            {
                string pos = StatusGridFormatter.LabelFor(Entry(kv.Key, 20f));
                string neg = StatusGridFormatter.LabelFor(Entry(kv.Key, -20f));
                Assert.Equal(kv.Value, pos);
                Assert.Equal(kv.Value, neg);                       // 负值取绝对值：与正值同形
                Assert.True(pos.Length <= 5, $"标签超长: {kv.Key} -> '{pos}'");
                Assert.DoesNotContain("+", pos);
                Assert.DoesNotContain("-", pos);
            }

            foreach (StatusStat stat in PercentStats)
            {
                string label = StatusGridFormatter.LabelFor(Entry(stat, 20f));
                Assert.EndsWith("%", label);
            }
            foreach (StatusStat stat in FlatStats)
            {
                string label = StatusGridFormatter.LabelFor(Entry(stat, 20f));
                Assert.DoesNotContain("%", label);
            }

            // 无数字标签不变（招架 / 反击 / 护印 / 免退）
            Assert.Equal("招架", StatusGridFormatter.LabelFor(Entry(StatusStat.Parry, 1f)));
            Assert.Equal("反击", StatusGridFormatter.LabelFor(Entry(StatusStat.CounterAttack, 1f)));
            Assert.Equal("护印", StatusGridFormatter.LabelFor(Entry(StatusStat.DeathWard, 1f)));
            Assert.Equal("免退", StatusGridFormatter.LabelFor(Entry(StatusStat.KnockbackImmune, 1f)));

            // 元素转换类型维：仍显示元素名（不补 %、不带符号）
            Assert.Equal("转冰", StatusGridFormatter.LabelFor(Entry(StatusStat.DamageConvertType, ElementConvertRules.ToCode(ElementConvertElement.Frost))));
            Assert.Equal("转属", StatusGridFormatter.LabelFor(Entry(StatusStat.DamageConvertType, 12f)));
        }

        [Fact]
        public void Label_NoPlusMinusSign_AndAbsValue()
        {
            // 负值不再带负号（方向交右上角箭头）；百分比与定值各自守口径
            Assert.Equal("移10%", StatusGridFormatter.LabelFor(Entry(StatusStat.MoveSpeedPct, -10f)));
            Assert.Equal("攻20%", StatusGridFormatter.LabelFor(Entry(StatusStat.DamagePct, 20f)));
            Assert.Equal("防20", StatusGridFormatter.LabelFor(Entry(StatusStat.ArmorFlat, -20f)));
            Assert.Equal("攻耗90%", StatusGridFormatter.LabelFor(Entry(StatusStat.AttackStaminaCostPct, -90f)));
            Assert.Equal("体126", StatusGridFormatter.LabelFor(Entry(StatusStat.StaminaMax, -126f)));
        }

        // ---------------------------------------------------------------- 2. IconRegistry → PngKey 映射

        private static int PngKeyCount()
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (StatusStat stat in Enum.GetValues(typeof(StatusStat)))
            {
                IconEntry e;
                Assert.True(IconRegistry.TryGetStat(stat.ToString(), out e), "StatTable 缺: " + stat);
                if (!string.IsNullOrEmpty(e.PngKey)) keys.Add(e.PngKey);
            }
            return keys.Count;
        }

        [Fact]
        public void IconRegistry_AllStatusStats_HavePngKeyPresentInCatalogAndOnDisk()
        {
            string iconsDir = Path.Combine(RepoRoot(), "data", "Icons");
            var catalog = new HashSet<string>(IconCatalog.IconKeys, StringComparer.Ordinal);

            foreach (StatusStat stat in Enum.GetValues(typeof(StatusStat)))
            {
                IconEntry e;
                Assert.True(IconRegistry.TryGetStat(stat.ToString(), out e), "StatTable 缺: " + stat);
                Assert.False(string.IsNullOrEmpty(e.PngKey), "StatusStat 缺 PngKey: " + stat);
                Assert.True(IconKeyRules.IsValidKey(e.PngKey), "PngKey 非法键: " + e.PngKey);
                Assert.StartsWith("buff_", e.PngKey);
                Assert.Contains(e.PngKey, catalog);
                Assert.True(File.Exists(Path.Combine(iconsDir, e.PngKey + ".png")), "缺 png 文件: " + e.PngKey);
            }
        }

        [Fact]
        public void IconRegistry_SynonymPairs_ShareOnePngKey_EightPairs_AreFortySixDistinctKeys()
        {
            // 尘 2026-12-16 拍板：8 对同义属性共用 1 张图（不拆）。
            var pairs = new[]
            {
                new { A = StatusStat.ArmorPct, B = StatusStat.ArmorFlat, Key = "buff_armor" },
                new { A = StatusStat.MaxHpPct, B = StatusStat.MaxHpFlat, Key = "buff_max_hp" },
                new { A = StatusStat.HpRegen, B = StatusStat.HpRegenPct, Key = "buff_hp_regen" },
                new { A = StatusStat.SpiritRegen, B = StatusStat.SpiritRegenPct, Key = "buff_spirit_regen" },
                new { A = StatusStat.StaminaRegen, B = StatusStat.StaminaRegenFlat, Key = "buff_stamina_regen" },
                new { A = StatusStat.StaminaCostPct, B = StatusStat.AttackStaminaCostPct, Key = "buff_stamina_cost" },
                new { A = StatusStat.DamageTakenPct, B = StatusStat.DamageTakenFlat, Key = "buff_damage_taken" },
                new { A = StatusStat.DamageConvertPct, B = StatusStat.DamageConvertType, Key = "buff_damage_convert" },
            };
            Assert.Equal(8, pairs.Length);
            foreach (var p in pairs)
            {
                IconEntry ea, eb;
                Assert.True(IconRegistry.TryGetStat(p.A.ToString(), out ea));
                Assert.True(IconRegistry.TryGetStat(p.B.ToString(), out eb));
                Assert.Equal(p.Key, ea.PngKey);
                Assert.Equal(p.Key, eb.PngKey);
            }
            // 54 个 StatusStat → 恰 46 个不同 buff_* 键（54 - 8 = 46）
            Assert.Equal(46, PngKeyCount());
        }

        [Theory]
        [InlineData("SE_DdSelfSpeed", "se_self_speed", GridBorderKind.BuffGreen)]
        [InlineData("SE_DdSlow", "se_slow", GridBorderKind.DebuffPurple)]
        [InlineData("SE_DdSwordField", "se_sword_field", GridBorderKind.DebuffPurple)]
        [InlineData("SE_DdDebuff", "se_debuff", GridBorderKind.DebuffRed)]
        [InlineData("SE_DdFood", "se_food", GridBorderKind.BuffGreen)]
        [InlineData("SE_DdFood_Elixir", "se_food_elixir", GridBorderKind.BuffGreen)]
        public void IconRegistry_StatusEffects_CarryPngKey_AndFoodBorderIsBuffGreen(string name, string pngKey, GridBorderKind border)
        {
            IconEntry e;
            Assert.True(IconRegistry.TryGetStatusEffect(name, out e));
            Assert.Equal(pngKey, e.PngKey);
            Assert.Equal(border, e.Border);   // SE_DdFood：BuffGold → BuffGreen（spec §2）
            Assert.Contains(pngKey, IconCatalog.IconKeys);
            Assert.True(File.Exists(Path.Combine(RepoRoot(), "data", "Icons", pngKey + ".png")));
        }

        [Fact]
        public void IconRegistry_FoodElixirPrefixFamily_UsesSeFoodElixir_AndUnknownHasNoPng()
        {
            IconEntry e;
            Assert.True(IconRegistry.TryGetStatusEffect("SE_DdFood_MeadElixir", out e));
            Assert.Equal("se_food_elixir", e.PngKey);
            Assert.Equal(GridBorderKind.BuffGreen, e.Border);

            // 未登记 SE_Dd* ⇒ Unknown 兜底：无 png 键（HUD 回退旧程序化问号 + 旧 tint）
            Assert.True(IconRegistry.TryGetStatusEffect("SE_DdBrandNew", out e));
            Assert.Equal(GridIconKind.Unknown, e.Kind);
            Assert.Equal("", e.PngKey);
            Assert.Equal("", IconRegistry.Unknown.PngKey);
        }

        [Theory]
        [InlineData(WeaknessMechanic.Stun, "mech_stun")]
        [InlineData(WeaknessMechanic.Reveal, "mech_reveal")]
        [InlineData(WeaknessMechanic.Overheat, "mech_overheat")]
        [InlineData(WeaknessMechanic.MoveLock, "mech_movelock")]
        [InlineData(WeaknessMechanic.WaterStaminaLock, "mech_dehydrate")]
        public void IconRegistry_MechanicPngKey_MapsFiveWeaknessFlags(WeaknessMechanic flag, string expected)
        {
            Assert.Equal(expected, IconRegistry.MechanicPngKey(flag));
            Assert.Contains(expected, IconCatalog.IconKeys);
            Assert.True(File.Exists(Path.Combine(RepoRoot(), "data", "Icons", expected + ".png")));
        }

        [Fact]
        public void IconRegistry_MechanicPngKey_None_IsEmpty()
        {
            Assert.Equal("", IconRegistry.MechanicPngKey(WeaknessMechanic.None));
        }

        [Fact]
        public void IconCatalog_KeyGroups_MatchSpecDistribution()
        {
            int item = 0, buff = 0, se = 0, mech = 0;
            foreach (string k in IconCatalog.IconKeys)
            {
                if (k.StartsWith("buff_", StringComparison.Ordinal)) buff++;
                else if (k.StartsWith("se_", StringComparison.Ordinal)) se++;
                else if (k.StartsWith("mech_", StringComparison.Ordinal)) mech++;
                else item++;
            }
            Assert.Equal(71, IconCatalog.IconKeys.Length);
            Assert.Equal(14, item);
            Assert.Equal(46, buff);
            Assert.Equal(6, se);
            Assert.Equal(5, mech);
        }

        // ---------------------------------------------------------------- 3. 格式化器 → 格子带 PngKey

        [Fact]
        public void Format_StatCells_CarryPngKey_SynonymPairSharesKey()
        {
            var cells = StatusGridFormatter.Format(new List<StatusHudEntry>
            {
                Entry(StatusStat.DamagePct, 20f),
                Entry(StatusStat.ArmorFlat, 12f),
                Entry(StatusStat.ArmorPct, 20f),
                Entry(StatusStat.DeathWard, 1f),
            });
            Assert.Equal(4, cells.Count);
            Assert.Equal("buff_damage", cells[0].PngKey);
            Assert.Equal("buff_armor", cells[1].PngKey);
            Assert.Equal("buff_armor", cells[2].PngKey);
            Assert.Equal("buff_death_ward", cells[3].PngKey);
            Assert.Equal("防12", cells[1].Label);
            Assert.Equal("护印", cells[3].Label);
        }

        [Fact]
        public void Format_TrueBodyAggregatedCell_CarriesFirstStatPngKey()
        {
            var cells = StatusGridFormatter.Format(new List<StatusHudEntry>
            {
                Entry(StatusStat.MoveSpeedPct, 30f, "form:truebody:move"),
                Entry(StatusStat.DamagePct, 20f, "form:truebody:dmg"),
            });
            var cell = Assert.Single(cells);
            Assert.Equal(GridBorderKind.TrueBody, cell.Border);
            Assert.Equal("buff_move_speed", cell.PngKey);
            Assert.Equal("真身", cell.Label);   // 真身聚合格标签仍为「真身」（无数字）
        }

        [Fact]
        public void AppendStatusEffectCells_CarryPngKey()
        {
            var cells = new List<StatusGridCell>();
            StatusGridFormatter.AppendStatusEffectCells(cells, new List<StatusGridFormatter.StatusEffectHudInput>
            {
                new StatusGridFormatter.StatusEffectHudInput { Name = "SE_DdFood", RemainingSeconds = 30f },
                new StatusGridFormatter.StatusEffectHudInput { Name = "SE_DdFood_Bread", RemainingSeconds = 10f },
                new StatusGridFormatter.StatusEffectHudInput { Name = "SE_DdSlow", RemainingSeconds = 5f },
            });
            Assert.Equal(3, cells.Count);
            // 剩余秒降序：SE_DdFood(30) → SE_DdFood_Bread(10) → SE_DdSlow(5)
            Assert.Equal("se_food", cells[0].PngKey);
            Assert.Equal("se_food_elixir", cells[1].PngKey);
            Assert.Equal("se_slow", cells[2].PngKey);
        }

        [Fact]
        public void AppendMechanicCells_CarryMechPngKeys()
        {
            var cells = new List<StatusGridCell>();
            StatusGridFormatter.AppendMechanicCells(cells,
                WeaknessMechanic.Stun | WeaknessMechanic.Reveal | WeaknessMechanic.Overheat | WeaknessMechanic.MoveLock | WeaknessMechanic.WaterStaminaLock,
                4f);
            Assert.Equal(5, cells.Count);
            Assert.Equal(new[] { "mech_stun", "mech_reveal", "mech_overheat", "mech_movelock", "mech_dehydrate" },
                cells.ConvertAll(c => c.PngKey).ToArray());
            foreach (var c in cells)
            {
                Assert.Equal(GridBorderKind.DebuffRed, c.Border);   // 机制格 → 红底 + ↓（底色/箭头由 HUD 按 Border 推导）
                Assert.True(c.IconDim);                            // 旧字段保留（新白剪影路径不应用，旧回退路径用）
            }
        }

        // ---------------------------------------------------------------- 4. DouluoHud 源码锁（新路径接线）

        [Fact]
        public void HudSourceLock_PngFirst_WhiteTint_FallbackKeepsOldTintAndIconDim()
        {
            string hud = ReadHud();
            Assert.Contains("Sprite pngSprite = string.IsNullOrEmpty(c.PngKey) ? null : ProcAssets.Resolve(c.PngKey, null);", hud);
            Assert.Contains("w.Icon.color = Color.white;", hud);
            // 旧回退路径一字不动：GridIconPainter 形状 + IconRegistry.TintOf tint + IconDim 压暗
            Assert.Contains("w.Icon.sprite = GridIconPainter.SpriteFor(c.Icon);", hud);
            Assert.Contains("Color tint = GridIconTint(c.Icon);", hud);
            Assert.Contains("uint rgba = IconRegistry.TintOf(kind);", hud);
            Assert.Contains("w.Icon.color = c.IconDim ? new Color(tint.r * 0.55f, tint.g * 0.55f, tint.b * 0.55f, 0.85f) : tint;", hud);

            int iResolve = hud.IndexOf("Sprite pngSprite = string.IsNullOrEmpty(c.PngKey)", StringComparison.Ordinal);
            int iIf = hud.IndexOf("if (pngSprite != null)", StringComparison.Ordinal);
            int iWhite = hud.IndexOf("w.Icon.color = Color.white;", StringComparison.Ordinal);
            int iElse = hud.IndexOf("                else\n", iIf, StringComparison.Ordinal);
            int iFallback = hud.IndexOf("w.Icon.sprite = GridIconPainter.SpriteFor(c.Icon);", StringComparison.Ordinal);
            Assert.True(iResolve > 0 && iIf > iResolve && iWhite > iIf && iWhite < iElse && iElse < iFallback);

            // 白剪影成功支路体内不得出现 IconDim（新路径不再压暗）；旧回退支路保留 IconDim
            string whiteBranch = hud.Substring(iIf, iElse - iIf);
            Assert.Contains("w.Icon.sprite = pngSprite;", whiteBranch);
            Assert.DoesNotContain("IconDim", whiteBranch);
            string fallbackBranch = hud.Substring(iElse, Math.Min(500, hud.Length - iElse));
            Assert.Contains("IconDim", fallbackBranch);
        }

        [Fact]
        public void HudSourceLock_CellBackdropColors_Arrow_GoldBorderThicken()
        {
            string hud = ReadHud();

            // 格内衬底色（spec §2）：BuffGreen/BuffGold 深墨绿、DebuffRed 深暗红、DebuffPurple 深紫、TrueBody 深蓝、默认深灰
            Assert.Contains("w.Inner.color = DdUiKit.K(GridCellBackdrop(c.Border));", hud);
            Assert.Contains("private static Color GridCellBackdrop(GridBorderKind kind)", hud);
            Assert.Contains("case GridBorderKind.BuffGreen:\n                case GridBorderKind.BuffGold: return new Color32(18, 64, 40, 235);", hud);
            Assert.Contains("case GridBorderKind.DebuffRed: return new Color32(78, 20, 20, 235);", hud);
            Assert.Contains("case GridBorderKind.DebuffPurple: return new Color32(52, 24, 72, 235);", hud);
            Assert.Contains("case GridBorderKind.TrueBody: return new Color32(24, 44, 84, 235);", hud);
            Assert.Contains("default: return new Color(0.06f, 0.07f, 0.08f, 0.92f);", hud);

            // CreateGridCell：保存 inner 引用 + 右上角 arrow 子节点（默认隐藏）
            Assert.Contains("public Image Inner;", hud);
            Assert.Contains("public Image Arrow;", hud);
            Assert.Contains("var inner = DdUiKit.NewImage(root, \"inner\"", hud);
            Assert.Contains("var arrow = DdUiKit.NewImage(root, \"arrow\", new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), new Vector2(-8f, -8f), new Vector2(12f, 12f), Color.white, null, Image.Type.Simple, false);", hud);
            Assert.Contains("arrow.gameObject.SetActive(false);", hud);
            Assert.Contains("Inner = inner, Arrow = arrow", hud);

            // 方向箭头：Buff* → ↑ 亮绿(160,245,175) / Debuff* → ↓ 亮红(255,150,140) / TrueBody·DeathSeal → 隐藏
            Assert.Contains("bool arrowUp = c.Border == GridBorderKind.BuffGreen || c.Border == GridBorderKind.BuffGold;", hud);
            Assert.Contains("bool showArrow = arrowUp || c.Border == GridBorderKind.DebuffRed || c.Border == GridBorderKind.DebuffPurple;", hud);
            Assert.Contains("w.Arrow.sprite = GridIconPainter.ArrowSprite(arrowUp);", hud);
            Assert.Contains("w.Arrow.color = DdUiKit.K(arrowUp ? new Color32(160, 245, 175, 255) : new Color32(255, 150, 140, 255));", hud);
            Assert.Contains("public static Sprite ArrowSprite(bool up)", hud);
            Assert.Contains("private static bool HitArrow(bool up, float u, float v)", hud);
            Assert.Contains("if (!up) v = 1f - v;", hud);

            // 永久增益 BuffGold：金框加粗（外扩 2px 总宽 = 每边 1px）
            Assert.Contains("float goldInflate = c.Border == GridBorderKind.BuffGold ? 2f : 0f;", hud);
            Assert.Contains("w.Border.rectTransform.sizeDelta = new Vector2(StatusGridFormatter.CellSize + goldInflate, StatusGridFormatter.CellSize + goldInflate);", hud);
        }
    }
}
