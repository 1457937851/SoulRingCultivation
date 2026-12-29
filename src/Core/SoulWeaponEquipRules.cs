using System.Text;

namespace DouluoDalu
{
    // ================================================================================================
    // N1 修单（器武魂真实装备失败）：装备门禁诊断 + 反射兜底决策 —— 纯核心规则（Core 层，离线可测）。
    // 只吃 Unity 侧读到的瞬时布尔值，不做任何 Unity/assembly_valheim 调用，保证 netstandard2.1 零依赖。
    //
    // 门禁清单（兜底决策消费）：
    // 原第 0 门「兽附体态」（N16 加，读 BeastForm.Active）已随器武魂留包波 F1 删除：兽武魂附体不再禁持械，兜底决策不再看附体态。
    // 原版 Humanoid.EquipItem 门禁顺序（assembly_valheim 1.0.21 反编译，humanoid_ilspy.cs:1055）：
    //   1 IsItemEquiped(item)                 → 已在某装备槽（重复装备）
    //   2 !m_inventory.ContainsItem(item)     → 不在背包
    //   3 InAttack() || InDodge()             → 攻击/翻滚中（瞬态）
    //   4 IsPlayer() && !IsDead() && IsSwimming() && !IsOnGround() → 游泳中且离地（瞬态）
    //   5 m_useDurability && m_durability<=0  → 耐久耗尽
    //   6 m_dlc 未安装 / worldLevel 过低      → 魂bound 武器恒不适用（不在此列）
    // ================================================================================================

    public static class SoulWeaponEquipRules
    {
        // 门禁的「失败态」快照（true = 该门禁把本次装备拦下）。IsValid 标记快照是否由真实玩家/物品读全（ReadGates 成功置 true；
        // null 入参或读取异常保持 false），避免「未读到任何门禁」被误判为「全绿」。
        public sealed class GateSnapshot
        {
            public bool IsValid;          // ReadGates 读全门禁后置 true；否则 false（快照不可用）
            public bool AlreadyEquipped;   // IsItemEquiped：已在某装备槽
            public bool NotInInventory;    // !ContainsItem：不在背包
            public bool InAttack;          // InAttack()：攻击中
            public bool InDodge;           // InDodge()：翻滚中
            public bool Swimming;          // IsSwimming() && !IsOnGround()：游泳中且离地
            public bool DurabilityBroken;  // m_useDurability && durability<=0：耐久耗尽
        }

        // 逐条人话诊断：返回失败门禁的拼接串；有效快照且门禁全绿（串为空）时表示失败来自外部改写
        // （如第三方插件的 EquipItem 改写），而非原版门禁。
        public static string DescribeFailedGates(GateSnapshot g)
        {
            if (g == null) return "门禁快照缺失";
            if (!g.IsValid) return "快照不可用";
            var sb = new StringBuilder();
            if (g.AlreadyEquipped) sb.Append("已在装备槽; ");
            if (g.NotInInventory) sb.Append("不在背包; ");
            if (g.InAttack) sb.Append("攻击中; ");
            if (g.InDodge) sb.Append("翻滚中; ");
            if (g.Swimming) sb.Append("游泳中; ");
            if (g.DurabilityBroken) sb.Append("耐久耗尽; ");
            return sb.ToString().TrimEnd(' ', ';');
        }

        // 装备失败人话文案：快照不可用 → 明确提示；有效且有门禁红灯 → 逐条列出；有效且全绿 → 点名外部改写嫌疑。
        public static string BuildEquipFailureMessage(GateSnapshot g)
        {
            if (g == null || !g.IsValid) return "快照不可用";
            string detail = DescribeFailedGates(g);
            return string.IsNullOrEmpty(detail)
                ? "六门禁全绿（疑似第三方改写 EquipItem）"
                : detail;
        }

        // 兜底决策：仅当快照有效、目标确系本人魂bound装备、且在背包、且无瞬态门禁（攻击/翻滚/游泳）时才允许反射兜底。
        // 无效快照一律不兜底（安全红线）；瞬态门禁期间反射直写装备槽会打断原版状态机。
        public static bool ShouldAttemptFallback(GateSnapshot g, bool isSoulboundItem)
        {
            if (g == null || !g.IsValid || !isSoulboundItem) return false;
            return !g.InAttack && !g.InDodge && !g.Swimming && !g.NotInInventory;
        }
    }
}
