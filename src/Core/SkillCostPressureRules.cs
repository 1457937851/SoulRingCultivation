using System;

namespace DouluoDalu
{
    /// <summary>
    /// C 平衡批「紧跟小批」①③（2026-12-14，尘拍板）的**代价压力单源**：
    /// <list type="number">
    /// <item>① 严·双必须红门谓词（红码 <see cref="SkillDefV3Lint.RZeroCostNoPressure"/>）——
    ///   红 ⇔ **NOT( cd &gt; 0 AND 有代价 )**（缺一即红）。</item>
    /// <item>③ 面板「设了持续扣 ⇒ 一次性缺省 10 自动清 0（可撤销）」的判据与决定表。</item>
    /// </list>
    ///
    /// <para>**为什么要单列一条规则类（禁第二份字面）**：红码判据、模板种子自检、工坊字段分类、
    /// 一次性缺省自动清零的决定表，全都要答「这条定义有没有代价」。过去只有一处判据（lint 内私有）——
    /// 现在四个面共用同一份，谁要改口径只改这里。</para>
    ///
    /// <para>**「有代价」三支（逐支有运行期消费点，实读）**：</para>
    /// <list type="bullet">
    /// <item>一次性：`cost_spirit` / `cost_stamina` / `cost_hp` 任一 &gt; 0（施放即扣，<c>SpiritCost</c>/…）；</item>
    /// <item>持续扣（drain）：<c>spirit_drain_per_sec</c>（根，引导每次结算拍扣）、
    ///   <c>toggle.enabled &amp;&amp; toggle.drain_per_sec</c>（开关开启期每秒扣，<c>SkillToggleRules</c>）、
    ///   <c>delivery_params</c> 的 zone 三键 <c>drain_spirit_pct/drain_hp_pct/drain_stamina_pct</c>（领域每秒按上限百分比扣，<c>SkillZoneDrainRules</c>）；</item>
    /// <item>物品：<c>cost_item</c>（prefab 非空 且 count &gt; 0，O-2=(a) 沿用）。</item>
    /// </list>
    ///
    /// <para>**不计入「代价」的 drain 面（实读排除，防白嫖洞）**：<c>channel.drain.kind/rate/cap</c> 是
    /// **扣量倍率曲线**（<c>SkillChannelCurveRules.Evaluate</c>：rate=0 ⇒ 倍数 1），它只在
    /// <c>SpiritDrainPerSec &gt; 0</c> 时才被求值乘积（<c>DdPrimitiveChannel</c>）⇒ 单独写一条倍率曲线
    /// 不产生任何扣费，不能当代价。故本判据只读 <c>SpiritDrainPerSec</c>，不读那条曲线。</para>
    /// </summary>
    public static class SkillCostPressureRules
    {
        // ---- 一次性代价 wire（与 ForgeFieldMetaTable common 层字段同名）----
        public const string CostSpiritWire = "cost_spirit";
        public const string CostStaminaWire = "cost_stamina";
        public const string CostHpWire = "cost_hp";

        // ---- 工坊新建缺省（纯量单源；与 ForgeFieldMetaTable 的 def 串逐值相等，有 xUnit 锁钉住）----
        public const float WorkshopDefaultCd = 5f;
        public const float WorkshopDefaultCostSpirit = 10f;
        public const float WorkshopDefaultCostStamina = 0f;
        public const float WorkshopDefaultCostHp = 0f;

        // ---- 持续扣（drain）wire 单源 ----
        /// <summary>trigger 层的引导每秒扣量 wire（写侧落根 <c>spirit_drain_per_sec</c>）。</summary>
        public const string TriggerDrainPerSecWire = "drain_per_sec";
        /// <summary>delivery.zone 的每秒百分比扣量三键（顺序固定，供遍历）。</summary>
        public static readonly string[] ZoneDrainWires = { "drain_spirit_pct", "drain_hp_pct", "drain_stamina_pct" };

        // ============================================================================================
        // 一、工坊字段分类（面板 ③ 的触发面与「作者手改过」跟踪面；层名取 ForgeFieldMetaTable 单源常量）
        // ============================================================================================

        /// <summary>该 meta 字段是否**一次性代价**字段（common 层 cost_spirit / cost_stamina / cost_hp）。</summary>
        public static bool IsOneShotMetaField(string layer, string field)
        {
            if (!string.Equals(layer, ForgeFieldMetaTable.LayerCommon, StringComparison.Ordinal)) return false;
            return string.Equals(field, CostSpiritWire, StringComparison.Ordinal)
                || string.Equals(field, CostStaminaWire, StringComparison.Ordinal)
                || string.Equals(field, CostHpWire, StringComparison.Ordinal);
        }

        /// <summary>
        /// 该 meta 字段是否**持续扣（drain）**字段（面板 ③ 的触发面）：
        /// trigger 层 <c>drain_per_sec</c> + delivery.zone 层三键。
        /// </summary>
        public static bool IsDrainMetaField(string layer, string field)
        {
            if (string.Equals(layer, ForgeFieldMetaTable.LayerTrigger, StringComparison.Ordinal))
                return string.Equals(field, TriggerDrainPerSecWire, StringComparison.Ordinal);
            if (string.Equals(layer, ForgeFieldMetaTable.LayerDeliveryZone, StringComparison.Ordinal))
            {
                for (int i = 0; i < ZoneDrainWires.Length; i++)
                {
                    if (string.Equals(field, ZoneDrainWires[i], StringComparison.Ordinal)) return true;
                }
            }
            return false;
        }

        // ============================================================================================
        // 二、代价压力谓词（红码判据唯一真源）
        // ============================================================================================

        /// <summary>cost_item 是否有效代价（prefab 非空 且 count &gt; 0）——O-2=(a) 判据唯一实现。</summary>
        public static bool HasCostItem(SkillDefV3 def)
        {
            SkillDefCostItemV3 item = def != null ? def.CostItem : null;
            return item != null && !string.IsNullOrEmpty(item.Prefab) && item.Count > 0;
        }

        /// <summary>一次性代价：三资源任一 &gt; 0（NaN/负值不算）。</summary>
        public static bool HasOneShotCost(SkillDefV3 def)
        {
            if (def == null) return false;
            return def.CostSpirit > 0f || def.CostStamina > 0f || def.CostHp > 0f;
        }

        /// <summary>
        /// 持续扣（drain）：根 <c>spirit_drain_per_sec</c> / 开关开启期 <c>toggle.drain_per_sec</c>
        /// （仅 <c>Enabled=true</c> 时运行期才扣）/ delivery_params 的 zone 三键 pct。
        /// <para>`channel.drain` 倍率曲线**不计**（见类头注：它只在 SpiritDrainPerSec&gt;0 时才有意义）。</para>
        /// </summary>
        public static bool HasOngoingCost(SkillDefV3 def)
        {
            if (def == null) return false;
            if (def.SpiritDrainPerSec > 0f) return true;
            if (def.Toggle != null && def.Toggle.Enabled && def.Toggle.DrainPerSec > 0f) return true;
            if (def.DeliveryParams != null)
            {
                for (int i = 0; i < ZoneDrainWires.Length; i++)
                {
                    string raw;
                    if (!def.DeliveryParams.TryGetValue(ZoneDrainWires[i], out raw)) continue;
                    float v;
                    if (SkillParamSyntax.TryParseNumber(raw, out v) && v > 0f) return true;
                }
            }
            return false;
        }

        /// <summary>「有代价」总判据 = 一次性 或 持续扣 或 有效物品成本。</summary>
        public static bool HasAnyCost(SkillDefV3 def)
        {
            return HasOneShotCost(def) || HasOngoingCost(def) || HasCostItem(def);
        }

        /// <summary>
        /// 严·双必须红门谓词（尘埃拍板 2026-12-14）：**红 ⇔ NOT( cd &gt; 0 AND 有代价 )**。
        /// <list type="bullet">
        /// <item>只给 CD 不给代价（0 耗 10s CD 白嫖）⇒ 红；</item>
        /// <item>只给代价不给 CD（10 魂力 0 CD 低耗速射）⇒ **红**（上一版只堵前者，这就是漏的洞）；</item>
        /// <item>两样都有 ⇒ 放行。</item>
        /// </list>
        /// <para>被动不适用（先判 Kind==Active）；开关技不豁免（沿用）；cost_item 沿用 O-2=(a)。</para>
        /// </summary>
        public static bool IsZeroCostNoPressure(SkillDefV3 def)
        {
            if (def == null || def.Kind != SkillDefKind.Active) return false;
            return !(def.Cd > 0f && HasAnyCost(def));
        }

        // ============================================================================================
        // 三、③ 面板「设持续扣 ⇒ 一次性缺省 10 清 0」决定表（纯 Core，xUnit 直测）
        // ============================================================================================

        /// <summary>③ 自动清零的结果（面板按它决定提示文案；<see cref="AlreadyHandled"/> = 幂等不重复通知）。</summary>
        public enum DrainOneShotDefaultsOutcome
        {
            /// <summary>没做事（无持续扣 / 空定义）。</summary>
            None = 0,
            /// <summary>已把一次性魂力缺省的 10 清为 0（提示 + 可撤销）。</summary>
            Cleared = 1,
            /// <summary>作者显式设过一次性代价（或值已不是工坊缺省）⇒ 不清，只给信息级提示。</summary>
            KeptExplicit = 2,
            /// <summary>本会话已处理过 ⇒ 幂等，不再通知。</summary>
            AlreadyHandled = 3
        }

        /// <summary>一次性三值是否**仍等于**工坊新建缺省（魂力 10 / 耐力 0 / 血 0）。</summary>
        public static bool IsAtWorkshopOneShotDefaults(SkillDefV3 def)
        {
            if (def == null) return false;
            return Math.Abs(def.CostSpirit - WorkshopDefaultCostSpirit) < 1e-4f
                && Math.Abs(def.CostStamina - WorkshopDefaultCostStamina) < 1e-4f
                && Math.Abs(def.CostHp - WorkshopDefaultCostHp) < 1e-4f;
        }

        /// <summary>
        /// ③ 政策边界（尘拍 ① 案 + 监工定界）的决定表。**只改编辑器草稿内存态**（点 3 的
        /// <c>def.CostSpirit = 0</c>），绝不碰已存数据/落盘库（由调用方即面板的 AfterEdit 快照承担可撤销）。
        /// <para>顺序（逐条按政策）：</para>
        /// <list type="number">
        /// <item>无持续扣 ⇒ None（什么都没做）；</item>
        /// <item>本会话已处理过 ⇒ AlreadyHandled（幂等不重复通知）；</item>
        /// <item>作者本次会话手改过任一次性代价字段，或已显式设了物品成本 ⇒ KeptExplicit（不清，只提示）；</item>
        /// <item>三值仍等于工坊缺省 ⇒ 清 <c>CostSpirit = 0</c>，返回 Cleared；</item>
        /// <item>三值已不是缺省（说明作者设过或已改）⇒ KeptExplicit（不碰）。</item>
        /// </list>
        /// </summary>
        public static DrainOneShotDefaultsOutcome ApplyDrainOneShotDefaults(
            SkillDefV3 def, bool authorEditedOneShotCost, bool alreadyHandledThisSession)
        {
            if (def == null) return DrainOneShotDefaultsOutcome.None;
            if (!HasOngoingCost(def)) return DrainOneShotDefaultsOutcome.None;
            if (alreadyHandledThisSession) return DrainOneShotDefaultsOutcome.AlreadyHandled;
            if (authorEditedOneShotCost || HasCostItem(def)) return DrainOneShotDefaultsOutcome.KeptExplicit;
            if (!IsAtWorkshopOneShotDefaults(def)) return DrainOneShotDefaultsOutcome.KeptExplicit;
            def.CostSpirit = 0f;
            return DrainOneShotDefaultsOutcome.Cleared;
        }

        /// <summary>③ 的提示文案（单源：Localization 键；已处理/无动作 ⇒ 空串 = 不提示）。</summary>
        public static string DrainOneShotDefaultsNotice(DrainOneShotDefaultsOutcome outcome)
        {
            switch (outcome)
            {
                case DrainOneShotDefaultsOutcome.Cleared: return L.T("forge_drain_default_zero_notice");
                case DrainOneShotDefaultsOutcome.KeptExplicit: return L.T("forge_drain_default_keep_notice");
                default: return "";
            }
        }
    }
}
