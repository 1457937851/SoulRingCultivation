using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// 小机制片 A · 矿石负重减免（W15 碎岩镐「负重如山」的「矿物重量减半」半句）。
    ///
    /// <para><b>为什么是「减重量」而不是「加上限」</b>：W15_A08a 的第一条载荷
    /// `apply_buff:stat=carry_weight` 给的是**负重上限 +150**（定值通道，消费点
    /// `PassiveRuntime.PatchPassiveMaxCarryWeight`）。原设计与技能名里的「矿物重量减半」是另一回事：
    /// 它改的是**物品本身的重量**，因此超重判定（`Player.IsEncumbered`）、自动拾取（`Player.AutoPickup`）、
    /// 重量 UI（`InventoryGui` / 径向背包）三条下游必须同时变——这三者读的都是同一个
    /// `Inventory.GetTotalWeight()`（原版 `Player::IsEncumbered` 的 IL 即
    /// `m_inventory.GetTotalWeight() &gt; GetMaxCarryWeight()`），故消费点单源落在那里
    ///（宿主薄壳 `<c>OreWeightRuntime</c>` 的 postfix），本类只提供**判据与算术**。</para>
    ///
    /// <para><b>为什么矿石白名单要写死</b>：原版没有「矿石」这个分类字段——`ItemDrop.ItemData.m_shared`
    /// 里没有 ore 语义（`m_itemType` 一律是 `Material`，冶炼前的矿石与皮革/树皮同级），
    /// `m_teleportable=false` 又同时覆盖「金属锭 / 龙蛋」等不该进本门的物品。故按 **prefab 名白名单**判定，
    /// 名字逐条取自本机 `valheim_Data/StreamingAssets/SoftRef/manifest_extended` 的
    /// `Assets/GameElements/Items/materials/*.prefab`（与 `WorldHookRules.OreNodePrefabs` 同一套取证口径：
    /// 宁可少算，也绝不把皮革/树皮/食物算成矿）。**刻意不含金属锭**（Copper / Iron / Silver / Bronze /
    /// BlackMetal / Flametal 等冶炼产物）：本技的幻想是「搬运矿石」，不是「搬运成品」。</para>
    ///
    /// <para><b>值域</b>：0 = 无减免（中性）；100 = 矿石完全不占负重。NaN / 负数 / 越界一律按中性或上限处理，
    /// 绝不发明「加重」（矿石越背越重这种效果不在本键的能力面内）。</para>
    /// </summary>
    public static class OreWeightRules
    {
        /// <summary>矿石负重减免百分比上限（100 = 矿石完全不占负重；再高按 100 处理）。</summary>
        public const float MaxOreWeightPct = 100f;

        // 矿石/岩体原料白名单（名称取证：valheim_Data/StreamingAssets/SoftRef/manifest_extended
        // → `Assets/GameElements/Items/materials/<Name>.prefab`，本机实读，禁凭印象加名字）。
        // 顺序按「矿石 → 矿渣 → 岩体」分组，仅用于人工核对；判定是大小写不敏感的哈希查表。
        private static readonly string[] OreItemPrefabs =
        {
            // 原矿（镐挖矿脉直接产出）
            "CopperOre",
            "TinOre",
            "IronOre",
            "SilverOre",
            "FlametalOre",
            "FlametalOreNew",
            "GoldOre",
            // 矿渣（砸碎金属构件/沉船残骸产出，与矿石同属冶炼原料）
            "IronScrap",
            "CopperScrap",
            "BronzeScrap",
            "BlackMetalScrap",
            // 岩体矿物（镐切岩层/结晶产出）
            "Obsidian",
            "Crystal",
            "Stone",
            "Grausten",
            "BlackMarble",
            "SulfurStone",
        };

        private static readonly HashSet<string> OreItemSet = BuildOreSet();

        private static HashSet<string> BuildOreSet()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < OreItemPrefabs.Length; i++) set.Add(OreItemPrefabs[i]);
            return set;
        }

        /// <summary>只读白名单视图（探针 / 文档 / 用例核对用；禁运行时改写）。</summary>
        public static IReadOnlyList<string> OreItems { get { return OreItemPrefabs; } }

        /// <summary>该 prefab 是否算矿石/岩体原料（大小写不敏感；空/null ⇒ false）。</summary>
        public static bool IsOreItem(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return false;
            return OreItemSet.Contains(prefabName);
        }

        /// <summary>
        /// 本帧/本次的**有效减免百分比**：NaN / ≤0 ⇒ 0（中性，不给减免也不发明加重）；
        /// &gt;0 时钳到 [0, <see cref="MaxOreWeightPct"/>]（越界不报错，越界由 lint/编辑期拦）。
        /// </summary>
        public static float EffectivePct(float oreWeightPct)
        {
            if (float.IsNaN(oreWeightPct) || oreWeightPct <= 0f) return 0f;
            if (float.IsPositiveInfinity(oreWeightPct)) return MaxOreWeightPct;
            return oreWeightPct >= MaxOreWeightPct ? MaxOreWeightPct : oreWeightPct;
        }

        /// <summary>
        /// 减免后的背包总重**纯函数**：<c>total − oreWeight × pct/100</c>，结果钳到 ≥ 0。
        /// <para>中性：总重非有限数 / ≤0 ⇒ 原样返回（脏值不外扩）；矿石权重 ≤0 或无有效 pct ⇒ 原样返回
        ///（没有矿可减就不动总重，也不「凭空减重」）。</para>
        /// <para>上界：扣减量不超过 <paramref name="oreWeight"/>（pct=100 时恰好扣光矿石那部分），
        /// 因此结果永不为负，且**永不超过**入参总重（减免只会变轻）。</para>
        /// </summary>
        public static float ComputeReducedTotal(float totalWeight, float oreWeight, float oreWeightPct)
        {
            if (float.IsNaN(totalWeight) || float.IsInfinity(totalWeight) || totalWeight <= 0f) return totalWeight;
            if (float.IsNaN(oreWeight) || oreWeight <= 0f) return totalWeight;
            float pct = EffectivePct(oreWeightPct);
            if (pct <= 0f) return totalWeight;
            float reduction = oreWeight * pct / 100f;
            if (reduction > oreWeight) reduction = oreWeight;
            float result = totalWeight - reduction;
            return result < 0f ? 0f : result;
        }
    }
}
