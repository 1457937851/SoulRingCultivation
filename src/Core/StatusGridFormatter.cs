using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ---------- 状态方格阵几何图标类别（UGUI 层按此绘制程序化 Texture2D） ----------

    public enum GridIconKind
    {
        /// <summary>剑：伤害 / 暴击 / 攻速 / 强击 / 招架 / 反击。</summary>
        Sword,

        /// <summary>盾：护甲 / 格挡 / 抗性 / 护盾值。</summary>
        Shield,

        /// <summary>火。</summary>
        Flame,

        /// <summary>雪。</summary>
        Frost,

        /// <summary>心：生命 / 吸血 / 回复。</summary>
        Heart,

        /// <summary>表盘：冷却缩减 / 体力消耗 / 硬直。</summary>
        Clock,

        /// <summary>链接：移速 / 负重 / 击退 / 坠落减免等通用项。</summary>
        Link,

        /// <summary>护印：死志护印。</summary>
        Seal,

        /// <summary>闪电。</summary>
        Bolt,

        /// <summary>星芒：魂力 / 体力 / 契合等资源项。</summary>
        Star,

        /// <summary>骷髅：毒素 / 敌人减益。</summary>
        Skull,

        // ---------- r30：语义化图标（每类一个形状；颜色由 UGUI 侧 TintFor 给，纹理仍是白色剪影） ----------
        /// <summary>伤害：斜置小剑（红）。</summary>
        Dmg,
        /// <summary>暴击：爆炸星形（黄）。</summary>
        Crit,
        /// <summary>暴击伤害：星形 + 小剑（橙红）。</summary>
        CritDmg,
        /// <summary>攻速：双闪电（黄）。</summary>
        AtkSpeed,
        /// <summary>护甲：实心盾（银）。</summary>
        Armor,
        /// <summary>格挡值：盾 + 十字（蓝）。</summary>
        Block,
        /// <summary>物抗：岩石盾（灰）。</summary>
        PhysRes,
        /// <summary>元素抗：盾 + 火焰纹（蓝紫）。</summary>
        ElemRes,
        /// <summary>全抗：金边盾（金）。</summary>
        ResAll,
        /// <summary>移速：跑鞋（绿）。</summary>
        Move,
        /// <summary>吸血：血滴（深红）。</summary>
        Lifesteal,
        /// <summary>冷却：沙漏（青）。</summary>
        Cdr,
        /// <summary>自身加速（SE_DdSelfSpeed）：跑鞋 + 风纹（绿）。</summary>
        SelfSpeed,
        /// <summary>减速（SE_DdSlow）：蜗牛壳（蓝）。</summary>
        Slow,
        /// <summary>剑域（SE_DdSwordField）：环形剑阵（银）。</summary>
        SwordField,
        /// <summary>敌人减益（SE_DdDebuff）：骷髅（紫）。</summary>
        Debuff,
        /// <summary>食物（SE_DdFood）：鸡腿（金）。</summary>
        Food,
        /// <summary>药剂（SE_DdFoodElixir）：药瓶（绿）。</summary>
        Elixir,

        /// <summary>r32：未登记 buff 的兜底形状（银色问号）。</summary>
        Unknown
    }

    /// <summary>方格描边颜色分类。</summary>
    public enum GridBorderKind
    {
        /// <summary>常驻增益（金）。</summary>
        BuffGold,

        /// <summary>限时增益（绿）。</summary>
        BuffGreen,

        /// <summary>减益（红）。</summary>
        DebuffRed,

        /// <summary>控制类减益：减速 / 攻速降低（紫）。</summary>
        DebuffPurple,

        /// <summary>70 级武魂真身（蓝）。</summary>
        TrueBody,

        /// <summary>死志护印（纯白）。</summary>
        DeathSeal
    }

    /// <summary>单个状态方格：图标 / 边框 / 倒计时 / 短标签 / 行列与局部坐标（UGUI 与单测共用）。</summary>
    public sealed class StatusGridCell
    {
        public string SourceKey = "";
        public GridIconKind Icon;
        public GridBorderKind Border;

        /// <summary>
        /// 白剪影 PNG 键（`Data/Icons/&lt;key&gt;.png`；空串 ⇒ HUD 回退旧程序化 `GridIconPainter` 图 + 旧 tint）。
        /// 属性格取 `IconRegistry` 对应条目的 PngKey；SE 格取 SE 条目 PngKey；机制格取 `mech_*` 键。
        /// </summary>
        public string PngKey = "";

        /// <summary>剩余整数秒数文本（常驻为空串）。</summary>
        public string SecondsText = "";

        /// <summary>极简数值短标签（如 攻20% / CD26% / 盾320，≤5 字符；方向由右上角箭头表达）。</summary>
        public string Label = "";

        /// <summary>图标灰：负值（虚弱/减益）图标变暗，区别于正增益（M5-05 切片 B）。</summary>
        public bool IconDim;

        /// <summary>行号（0 = 最下行，向上折行）。</summary>
        public int Row;

        /// <summary>列号（0 = 最右列，向左生长）。</summary>
        public int Col;

        /// <summary>相对网格锚点（右下角）的横向局部偏移（≤0）。</summary>
        public float LocalX;

        /// <summary>相对网格锚点的纵向局部偏移（≥0）。</summary>
        public float LocalY;
    }

    /// <summary>
    /// 状态方格阵纯格式化器：把 StatusLedger.GetHudEntries 快照转为
    /// 「右对齐向左生长、每行最多 6 格、超出自动向上折行」的迷你几何方格数据列表。
    /// </summary>
    public static class StatusGridFormatter
    {
        /// <summary>每行最大格数。</summary>
        public const int MaxCols = 6;

        /// <summary>方格边长（像素）。</summary>
        public const float CellSize = 34f;

        /// <summary>方格间距（像素）。</summary>
        public const float Gap = 4f;

        /// <summary>格下短标签高度（像素），纵向步长已为其预留。</summary>
        public const float LabelHeight = 10f;

        /// <summary>横向步长：格宽 + 间距。</summary>
        public const float CellStepX = CellSize + Gap;

        /// <summary>纵向步长：格高 + 标签高 + 间距（保证标签不压上一行格子）。</summary>
        public const float CellStepY = CellSize + LabelHeight + Gap;

        /// <summary>常驻被动源键前缀：属性面板已有汇总，不挤占临时状态方格阵。</summary>
        public const string PermanentPassivePrefix = "passive:perm:";

        /// <summary>武魂真身源键前缀。</summary>
        public const string TrueBodySourcePrefix = "form:truebody:";

        public static List<StatusGridCell> Format(IReadOnlyList<StatusHudEntry> entries)
        {
            var cells = new List<StatusGridCell>();
            if (entries == null) return cells;

            // M5-07 S3：真身期 form:truebody:* 多键聚合成 1 格（06 后每类真身写 2–5 键，避免状态格刷一排同前缀格）。
            // 聚合格取第一条 Stat/图标、最大剩余秒、标签「真身」、金边沿用；插回首个真身键原本的位置保持右对齐顺序。
            // form:weak:* 不落入 TrueBodySourcePrefix（独立前缀），虚弱格照旧逐键独立显示。
            StatusHudEntry trueBodyFirst = null;
            int trueBodyInsertIndex = -1;
            float trueBodyMaxRemaining = float.NegativeInfinity;

            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e == null) continue;
                if (e.SourceKey != null && e.SourceKey.StartsWith(PermanentPassivePrefix, StringComparison.Ordinal)) continue;
                // 物种被动（form:beast:spp_*）：附体期先天特质，属性面板汇总照常读账本，
                // 不挤占临时状态方格阵（否则附体 5 格 → 7~8 格折两行，且同标签「移10%」重复）。
                if (e.SourceKey != null && e.SourceKey.StartsWith(BeastSpeciesTraitRules.SourcePrefix, StringComparison.Ordinal)) continue;

                if (e.SourceKey != null && e.SourceKey.StartsWith(TrueBodySourcePrefix, StringComparison.Ordinal))
                {
                    if (trueBodyFirst == null)
                    {
                        trueBodyFirst = e;
                        trueBodyInsertIndex = cells.Count;
                    }
                    if (e.RemainingSeconds > trueBodyMaxRemaining) trueBodyMaxRemaining = e.RemainingSeconds;
                    continue;
                }

                var cell = new StatusGridCell
                {
                    SourceKey = e.SourceKey ?? "",
                    Icon = IconFor(e.Stat),
                    PngKey = IconRegistry.StatOrUnknown(e.Stat).PngKey,
                    Border = BorderFor(e),
                    SecondsText = SecondsTextFor(e),
                    Label = LabelFor(e),
                    IconDim = e.Value < 0f
                };
                Place(cell, cells.Count);
                cells.Add(cell);
            }

            if (trueBodyFirst != null)
            {
                var aggregated = new StatusGridCell
                {
                    SourceKey = trueBodyFirst.SourceKey ?? "",
                    Icon = IconFor(trueBodyFirst.Stat),
                    PngKey = IconRegistry.StatOrUnknown(trueBodyFirst.Stat).PngKey,
                    Border = GridBorderKind.TrueBody,
                    SecondsText = SecondsTextForRemaining(trueBodyMaxRemaining),
                    Label = "真身",
                    IconDim = false
                };
                cells.Insert(trueBodyInsertIndex, aggregated);
                Reflow(cells);
            }

            return cells;
        }

        // ---------- r31：状态效果（SE_Dd*）格子 ----------
        // HUD 状态格除账本属性条目外，还要显示当前生效的 6 类自定义 SE。原版 Rested/Wet 等一律过滤。
        // 顺序约定：**属性格在前、SE 格在后**（账本条目是玩家自己叠的，优先级更高）；SE 内部按剩余秒降序
        // （快到期的靠前，便于抢补）。数量完全动态（0~N），过期/死亡自然消失。

        // r32 扩展方式（两步）：
        //   ① 形状已存在 ⇒ 只改 IconRegistry 表加一行（key + kind + tint + label [+ border]）；
        //   ② 需要新形状 ⇒ IconRegistry.KindTints 加一行 tint，再去 DouluoHud.GridIconPainter.Hit 加一个 case。
        /// <summary>一条待显示的状态效果（Core 不认识 UnityEngine.StatusEffect，由宿主转成这个最小结构）。</summary>
        public struct StatusEffectHudInput
        {
            public string Name;
            public float RemainingSeconds;
        }

        /// <summary>r31：SE 名 → 图标 / 边框 / 短标签（白名单 6 类；未知名返回 false，调用方跳过）。</summary>
        public static bool TryMapStatusEffect(string statusEffectName, out GridIconKind icon, out GridBorderKind border, out string label)
        {
            // r32：改查 IconRegistry。命中（含 SE_Dd* 前缀兜底）⇒ true；原版 SE（Rested/Wet 等）⇒ false 不显示。
            IconEntry entry;
            if (IconRegistry.TryGetStatusEffect(statusEffectName, out entry))
            {
                icon = entry.Kind; border = entry.Border; label = entry.Label;
                return true;
            }
            icon = GridIconKind.Link; border = GridBorderKind.BuffGold; label = "";
            return false;
        }

        /// <summary>
        /// r31：把当前生效的自定义 SE 追加为格子（白名单外的名字整条跳过）。
        /// 追加位置接在既有格子之后（属性格在前），SE 之间按剩余秒降序；剩余秒 ≤0 显示空串，不显示负数。
        /// </summary>
        public static void AppendStatusEffectCells(List<StatusGridCell> cells, IList<StatusEffectHudInput> effects)
        {
            if (cells == null || effects == null || effects.Count == 0) return;
            var picked = new List<StatusEffectHudInput>();
            for (int i = 0; i < effects.Count; i++)
            {
                GridIconKind icon; GridBorderKind border; string label;
                if (!TryMapStatusEffect(effects[i].Name, out icon, out border, out label)) continue;
                picked.Add(effects[i]);
            }
            if (picked.Count == 0) return;
            picked.Sort(delegate (StatusEffectHudInput a, StatusEffectHudInput b)
            {
                return b.RemainingSeconds.CompareTo(a.RemainingSeconds);   // 剩余秒降序
            });
            for (int i = 0; i < picked.Count; i++)
            {
                GridIconKind icon; GridBorderKind border; string label;
                if (!TryMapStatusEffect(picked[i].Name, out icon, out border, out label)) continue;
                IconEntry seEntry;
                string sePngKey = IconRegistry.TryGetStatusEffect(picked[i].Name, out seEntry) ? seEntry.PngKey : "";
                var cell = new StatusGridCell
                {
                    SourceKey = "se:" + (picked[i].Name ?? ""),
                    Icon = icon,
                    PngKey = sePngKey,
                    Border = border,
                    SecondsText = picked[i].RemainingSeconds > 0.05f
                        ? Math.Ceiling(picked[i].RemainingSeconds).ToString("0", CultureInfo.InvariantCulture)
                        : "",
                    Label = label,
                    IconDim = false
                };
                Place(cell, cells.Count);
                cells.Add(cell);
            }
        }

        /// <summary>按剩余秒数生成倒计时文本（聚合格复用：永久/无限返回空串，否则向上取整）。</summary>
        private static string SecondsTextForRemaining(float remainingSeconds)
        {
            if (float.IsPositiveInfinity(remainingSeconds)) return "";
            return Math.Ceiling(Math.Max(0f, remainingSeconds)).ToString("0", CultureInfo.InvariantCulture);
        }

        /// <summary>插入聚合格后重排行列与局部坐标，保持右对齐向左生长、6 格折行的既有布局契约。</summary>
        private static void Reflow(List<StatusGridCell> cells)
        {
            for (int i = 0; i < cells.Count; i++) Place(cells[i], i);
        }

        /// <summary>右对齐向左生长布局：index 0 = 最下行最右；每满 6 格向上折一行。</summary>
        public static void Place(StatusGridCell cell, int index)
        {
            if (cell == null) return;
            int safe = Math.Max(0, index);
            cell.Row = safe / MaxCols;
            cell.Col = safe % MaxCols;
            cell.LocalX = -cell.Col * CellStepX;
            cell.LocalY = cell.Row * CellStepY;
        }

        // ---------- 虚弱特殊机制图标（M5-05 切片 E：毒虫/飞行/特殊 HUD 可见） ----------
        // 毒虫（Stun|Reveal）无账本键，账本方格阵不可见；此处按 ActiveMechanic 追加「灰格机制图标」，
        // 独立于账本条目。图标灰沿用 IconDim 口径（负值/虚弱统一变暗），边框用减益红。

        /// <summary>
        /// 把当前生效的虚弱特殊机制追加为灰格机制图标（每置位一个，顺序：眩晕 > 显形 > 过热 > 移锁 > 脱水）。
        /// mechanic=None 或 cells=null 时无操作；纯函数可离线单测。
        /// </summary>
        public static void AppendMechanicCells(List<StatusGridCell> cells, WeaknessMechanic mechanic, float remainingSeconds)
        {
            if (cells == null || mechanic == WeaknessMechanic.None) return;
            string seconds = remainingSeconds > 0f
                ? Math.Ceiling(remainingSeconds).ToString("0", CultureInfo.InvariantCulture)
                : "";
            if ((mechanic & WeaknessMechanic.Stun) != 0)
                cells.Add(MechanicCell(GridIconKind.Bolt, "眩晕", seconds, cells.Count, IconRegistry.MechanicPngKey(WeaknessMechanic.Stun)));
            if ((mechanic & WeaknessMechanic.Reveal) != 0)
                cells.Add(MechanicCell(GridIconKind.Skull, "显形", seconds, cells.Count, IconRegistry.MechanicPngKey(WeaknessMechanic.Reveal)));
            if ((mechanic & WeaknessMechanic.Overheat) != 0)
                cells.Add(MechanicCell(GridIconKind.Flame, "过热", seconds, cells.Count, IconRegistry.MechanicPngKey(WeaknessMechanic.Overheat)));
            if ((mechanic & WeaknessMechanic.MoveLock) != 0)
                cells.Add(MechanicCell(GridIconKind.Link, "移锁", seconds, cells.Count, IconRegistry.MechanicPngKey(WeaknessMechanic.MoveLock)));
            if ((mechanic & WeaknessMechanic.WaterStaminaLock) != 0)
                cells.Add(MechanicCell(GridIconKind.Frost, "脱水", seconds, cells.Count, IconRegistry.MechanicPngKey(WeaknessMechanic.WaterStaminaLock)));
        }

        private static StatusGridCell MechanicCell(GridIconKind icon, string label, string secondsText, int index, string pngKey)
        {
            var cell = new StatusGridCell
            {
                SourceKey = "form:weak:mechanic",
                Icon = icon,
                PngKey = pngKey ?? "",
                Border = GridBorderKind.DebuffRed,
                SecondsText = secondsText,
                Label = label,
                IconDim = true
            };
            Place(cell, index);
            return cell;
        }

        public static string SecondsTextFor(StatusHudEntry e)
        {
            if (e == null) return "";
            if (e.IsPermanent || float.IsPositiveInfinity(e.RemainingSeconds)) return "";
            return Math.Ceiling(Math.Max(0f, e.RemainingSeconds)).ToString("0", CultureInfo.InvariantCulture);
        }

        public static GridBorderKind BorderFor(StatusHudEntry e)
        {
            if (e == null) return GridBorderKind.BuffGreen;
            if (e.Stat == StatusStat.DeathWard) return GridBorderKind.DeathSeal;
            if (e.SourceKey != null && e.SourceKey.StartsWith(TrueBodySourcePrefix, StringComparison.Ordinal))
                return GridBorderKind.TrueBody;
            if (e.Value < 0f)
            {
                // 控制类减益（减速 / 攻速降低）→ 紫；其余减益 → 红
                if (e.Stat == StatusStat.MoveSpeedPct || e.Stat == StatusStat.AttackSpeedPct)
                    return GridBorderKind.DebuffPurple;
                return GridBorderKind.DebuffRed;
            }
            if (e.IsPermanent) return GridBorderKind.BuffGold;
            return GridBorderKind.BuffGreen;
        }

        /// <summary>r30：状态效果名 → 语义图标（SE_Dd* 家族；未知名回落 Link）。</summary>
        public static GridIconKind IconForStatusEffect(string statusEffectName)
        {
            IconEntry entry;
            // r32：改查 IconRegistry（未登记的原版 SE 回落到 Link，仅作「形状」用途；
            // HUD 是否显示由 TryMapStatusEffect 的布尔返回值决定，不受这里影响）。
            return IconRegistry.TryGetStatusEffect(statusEffectName, out entry) ? entry.Kind : GridIconKind.Link;
        }

        /// <summary>
        /// r32：属性键 → 图标形状。改查 <see cref="IconRegistry"/>（数据驱动）；
        /// 未登记一律回落 Unknown 问号，不再落到「心/链」这种误导性图标。
        /// 【新增属性 buff】只需在 IconRegistry.StatTable 加一行，本方法不用动。
        /// </summary>
        public static GridIconKind IconFor(StatusStat stat)
        {
            return IconRegistry.StatOrUnknown(stat).Kind;
        }

        /// <summary>
        /// 极简数值短标签：格下小字，一眼读值。
        /// 2026-12-16 定稿（HUD buff 图标改造）：方向由右上角 ↑/↓ 箭头表达 ⇒ 文字不带 +/-、数值取绝对值；
        /// 百分比属性（35 个）补「%」、定值属性（14 个）不加 %；长度上限 ≤5 字符（两字前缀 + 数字 + %）。
        /// 无数字标签（招架 / 反击 / 护印 / 免退 / 转X）不变。
        /// </summary>
        public static string LabelFor(StatusHudEntry e)
        {
            if (e == null) return "";
            switch (e.Stat)
            {
                case StatusStat.Parry: return "招架";
                case StatusStat.CounterAttack: return "反击";
                case StatusStat.DeathWard: return "护印";

                // ---- 百分比属性（35 个）：前缀 + |值| + % ----
                case StatusStat.DamagePct: return Pct("攻", e.Value);
                case StatusStat.CritChancePct: return Pct("暴", e.Value);
                case StatusStat.CritDamagePct: return Pct("爆", e.Value);
                case StatusStat.AttackSpeedPct: return Pct("速", e.Value);
                case StatusStat.MoveSpeedPct: return Pct("移", e.Value);
                case StatusStat.ArmorPct: return Pct("防", e.Value);
                case StatusStat.BlockReducePct: return Pct("格减", e.Value);
                case StatusStat.PhysResPct: return Pct("物", e.Value);
                case StatusStat.ElemResPct: return Pct("元", e.Value);
                case StatusStat.ResAllPct: return Pct("抗", e.Value);
                case StatusStat.FireResPct: return Pct("火", e.Value);
                case StatusStat.FrostResPct: return Pct("冰", e.Value);
                case StatusStat.LightningResPct: return Pct("雷", e.Value);
                case StatusStat.PoisonResPct: return Pct("毒", e.Value);
                case StatusStat.LifestealPct: return Pct("吸", e.Value);
                case StatusStat.MaxHpPct: return Pct("血", e.Value);
                case StatusStat.HpRegenPct: return Pct("血速", e.Value);
                case StatusStat.SpiritRegenPct: return Pct("魂速", e.Value);
                case StatusStat.StaminaCostPct: return Pct("耗", e.Value);
                case StatusStat.AttackStaminaCostPct: return Pct("攻耗", e.Value);
                case StatusStat.SpiritCostPct: return Pct("节魂", e.Value);
                case StatusStat.DamageTakenPct: return Pct("减伤", e.Value);
                case StatusStat.ReflectPct: return Pct("反伤", e.Value);
                case StatusStat.SwimSpeedPct: return Pct("泳", e.Value);
                case StatusStat.StaggerPct: return Pct("硬", e.Value);
                case StatusStat.KnockbackPct: return Pct("退", e.Value);
                case StatusStat.AffinityGainPct: return Pct("契", e.Value);
                case StatusStat.FallDmgReducePct: return Pct("坠", e.Value);
                case StatusStat.BuildCostScalePct: return Pct("省", e.Value);
                case StatusStat.CooldownPct: return Pct("CD", e.Value);
                case StatusStat.NextAttackPct: return Pct("强", e.Value);
                case StatusStat.LifeShieldPct: return Pct("转盾", e.Value);
                case StatusStat.AttackIntervalPct: return Pct("射隔", e.Value);
                case StatusStat.OreWeightPct: return Pct("矿重", e.Value);
                case StatusStat.DamageConvertPct: return Pct("转", e.Value);

                // ---- 定值属性（14 个）：前缀 + |值|，不加 % ----
                case StatusStat.ArmorFlat: return Flat("防", e.Value);
                case StatusStat.BlockValueFlat: return Flat("挡", e.Value);
                case StatusStat.MaxHpFlat: return Flat("血", e.Value);
                case StatusStat.HpRegen: return Flat("回", e.Value);
                case StatusStat.SpiritMaxFlat: return Flat("魂", e.Value);
                case StatusStat.SpiritRegen: return Flat("魂回", e.Value);
                case StatusStat.StaminaMax: return Flat("体", e.Value);
                case StatusStat.StaminaRegen: return Flat("体回", e.Value);
                case StatusStat.StaminaRegenFlat: return Flat("体补", e.Value);
                case StatusStat.CarryWeight: return Flat("负", e.Value);
                case StatusStat.ShieldHP: return Flat("盾", e.Value);
                case StatusStat.DamageTakenFlat: return Flat("固减", e.Value);
                case StatusStat.BlockStun: return Flat("盾晕", e.Value);
                case StatusStat.HitImmune: return Flat("免伤", e.Value);

                case StatusStat.KnockbackImmune: return "免退";
                // P0-3：目标元素编码 ⇒ 显示元素名（「转冰」= 2 字符），非法编码显示「转属」
                //（= 该条目不生效，见 StatusLedger.TryResolveElementConversion）。
                case StatusStat.DamageConvertType: return "转" + ElementConvertShortLabel(e.Value);
                default:
                    return string.IsNullOrEmpty(e.DisplayName) ? e.Stat.ToString() : e.DisplayName;
            }
        }

        /// <summary>
        /// P0-3：目标元素编码 → 单字短标签（火/冰/雷/毒）；编码非法（None/越界/非整数）⇒ 「属」。
        /// 只给状态格用（≤1 字符，保证「转冰」这类标签整体 ≤2 字符），不承担词表职责。
        /// </summary>
        private static string ElementConvertShortLabel(float code)
        {
            switch (ElementConvertRules.FromCode(code))
            {
                case ElementConvertElement.Fire: return "火";
                case ElementConvertElement.Frost: return "冰";
                case ElementConvertElement.Lightning: return "雷";
                case ElementConvertElement.Poison: return "毒";
                default: return "属";
            }
        }

        /// <summary>
        /// 百分比属性短标签：前缀 + 绝对值整数 + 「%」（攻20% / 减伤20% / CD26%）。
        /// 负值取绝对值（方向交给右上角箭头）；11 个两字前缀 + % = 5 字符（上限 4→5，不缩字）。
        /// </summary>
        private static string Pct(string prefix, float value)
        {
            return prefix + Math.Abs(value).ToString("0", CultureInfo.InvariantCulture) + "%";
        }

        /// <summary>定值属性短标签：前缀 + 绝对值整数，不加 %（防12 / 挡240 / 盾320 / 固减18）。</summary>
        private static string Flat(string prefix, float value)
        {
            return prefix + Math.Abs(value).ToString("0", CultureInfo.InvariantCulture);
        }
    }
}
