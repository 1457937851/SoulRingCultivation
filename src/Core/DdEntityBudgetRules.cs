using System;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-14c 实体分类计数预算（纯核心层，零 Unity）：施放前「每玩家实体预算」判定。
    // 计数来源（宿主 DdEntityBudgetRuntime 聚合，账本接口已由 09/11 单备好）：
    //   Summon/Zone/Trap/Projectile → DdEntityHandleRuntime.CountByOwner（每 owner 真实生产已接）；
    // 计划新增（PlannedAdd）：从 SkillPrimitivePlan 提取 Summon 效果块数量 + 投射物投送 count。
    // 判定单源本函数（Allows）：超限 = 拒绝施放（OverBudget 人话 + 审计），与 10 单消耗门同一层。
    //
    // 诚实口径（三层权威 §3.1）：本判定是 L3 防御性兜底（本机 owner 权威），**不防改过的客户端**
    // （它可以直接跳过本函数）；它防的是「正常客户端上参数越界/重复召唤把场景塞爆」。
    // ============================================================================================

    /// <summary>当前实体占用快照（宿主从账本聚合；只读纯数据）。</summary>
    public sealed class DdEntityBudgetSnapshot
    {
        public int Zone;
        public int Trap;
        public int Summon;
        public int Projectile;

        public int Total { get { return Zone + Trap + Summon + Projectile; } }

        public int Of(DdEntityKind kind)
        {
            switch (kind)
            {
                case DdEntityKind.Zone: return Zone;
                case DdEntityKind.Trap: return Trap;
                case DdEntityKind.Summon: return Summon;
                default: return Projectile;
            }
        }
    }

    /// <summary>一次计划施放将新增的实体数（从计划提取；纯数据）。</summary>
    public sealed class PlannedEntityAdd
    {
        public int Zone;
        public int Trap;
        public int Summon;
        public int Projectile;

        public int Total { get { return Zone + Trap + Summon + Projectile; } }

        public bool IsEmpty { get { return Zone <= 0 && Trap <= 0 && Summon <= 0 && Projectile <= 0; } }
    }

    public enum DdEntityBudgetVerdict
    {
        Allowed = 0,
        OverLimit = 1,
    }

    public static class DdEntityBudgetRules
    {
        /// <summary>
        /// 从计划提取「本次施放将新增的实体数」：
        ///   Summon 效果块 → count（0/未声明 = 1，与 SummonParams.EffectiveCount 同口径）；
        ///   投射物投送 → count（0/未声明 = 1）；PersistentZone 投送 → 1（域）。
        /// 只读不裁（裁量在 Allows；写门已把单技 count 钳进治理上限，这里拿到的已是合法值）。
        /// </summary>
        public static PlannedEntityAdd PlannedAdd(SkillPrimitivePlan plan)
        {
            var add = new PlannedEntityAdd();
            if (plan == null || plan.Payloads == null) return add;

            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                var p = plan.Payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.Summon) continue;
                int count = 0;
                var map = p.RawParams ?? SkillParamMap.Empty;
                string raw = map.GetRaw("count");
                if (string.IsNullOrEmpty(raw) || !int.TryParse(raw, System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out count) || count <= 0) count = 1;
                add.Summon += count;
            }

            if (plan.Delivery != null && plan.Delivery.Kind == SkillDelivery.Projectile)
            {
                // 投送 count（0/未声明 = 1；编译层已读好 DeliveryPlan.Count，不做二次解析）
                add.Projectile += plan.Delivery.Count > 0 ? plan.Delivery.Count : 1;
            }
            else if (plan.Delivery != null && plan.Delivery.Kind == SkillDelivery.PersistentZone)
            {
                // 持续区域投送：陷阱（trigger_on_enter）/ 域各计 1（与 DdEntityHandleRuntime 登记 kind 同源）
                if (plan.Delivery.TriggerOnEnter) add.Trap += 1;
                else add.Zone += 1;
            }
            return add;
        }

        /// <summary>
        /// 预算判定（表驱动）：现有占用 + 计划新增 逐 kind 比对治理上限，再比合计上限。
        /// 任一超限 → OverLimit（detailZh 是人话补充，<paramref name="exceeded"/> 是超限类别）。
        /// 上限 ≤ 0 = 该类不限（0 语义与「目标数 0=不限」同口径）。
        /// </summary>
        public static DdEntityBudgetVerdict Allows(
            DdEntityBudgetSnapshot current,
            SkillGovernanceLimitValues limits,
            PlannedEntityAdd add,
            out string detailZh,
            out DdEntityKind exceeded)
        {
            detailZh = "";
            exceeded = DdEntityKind.Summon;
            var v = limits ?? SkillGovernanceLimitValues.Defaults;
            var cur = current ?? new DdEntityBudgetSnapshot();
            var planned = add ?? new PlannedEntityAdd();

            if (v.MaxSummonsPerPlayer > 0 && cur.Summon + planned.Summon > v.MaxSummonsPerPlayer)
            {
                exceeded = DdEntityKind.Summon;
                detailZh = "召唤已达每玩家上限 " + v.MaxSummonsPerPlayer + "（现有 " + cur.Summon + " + 本次 " + planned.Summon + "）";
                return DdEntityBudgetVerdict.OverLimit;
            }
            // P1-3：单类判定统一「本次计划新增该 kind 时才核账」（cur + planned > cap）——
            // 空计划/纯伤害技不再被「已有 4 片域」误拒（域/陷阱旧「已满即拒再放」口径已删）。
            if (v.MaxZonePerPlayer > 0 && planned.Zone > 0 && cur.Zone + planned.Zone > v.MaxZonePerPlayer)
            {
                exceeded = DdEntityKind.Zone;
                detailZh = "领域已达每玩家上限 " + v.MaxZonePerPlayer + "（现有 " + cur.Zone + " + 本次 " + planned.Zone + "）";
                return DdEntityBudgetVerdict.OverLimit;
            }
            if (v.MaxTrapPerPlayer > 0 && planned.Trap > 0 && cur.Trap + planned.Trap > v.MaxTrapPerPlayer)
            {
                exceeded = DdEntityKind.Trap;
                detailZh = "陷阱已达每玩家上限 " + v.MaxTrapPerPlayer + "（现有 " + cur.Trap + " + 本次 " + planned.Trap + "）";
                return DdEntityBudgetVerdict.OverLimit;
            }
            if (v.MaxProjectilePerPlayer > 0 && cur.Projectile + planned.Projectile > v.MaxProjectilePerPlayer)
            {
                exceeded = DdEntityKind.Projectile;
                detailZh = "投射物已达每玩家上限 " + v.MaxProjectilePerPlayer + "（现有 " + cur.Projectile + " + 本次 " + planned.Projectile + "）";
                return DdEntityBudgetVerdict.OverLimit;
            }
            if (v.MaxEntityTotalPerPlayer > 0 && cur.Total + planned.Total > v.MaxEntityTotalPerPlayer)
            {
                exceeded = DdEntityKind.Summon;
                detailZh = "实体合计已达每玩家上限 " + v.MaxEntityTotalPerPlayer + "（现有 " + cur.Total + " + 本次 " + planned.Total + "）";
                return DdEntityBudgetVerdict.OverLimit;
            }
            return DdEntityBudgetVerdict.Allowed;
        }
    }
}
