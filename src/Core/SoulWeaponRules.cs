using System;

namespace DouluoDalu
{
    // 器武魂「主伤类型判定」与「双手武器倍率」纯规则（零 Unity 依赖，供 SkillSystem 与 xUnit 共用）
    public static class SoulWeaponRules
    {
        public const string None = "";
        public const string Blunt = "blunt";
        public const string Slash = "slash";
        public const string Pierce = "pierce";
        public const string Fire = "fire";
        public const string Frost = "frost";
        public const string Poison = "poison";
        public const string Lightning = "lightning";
        public const string Spirit = "spirit";

        // 法杖（W10）各档兜底伤害类型：仅当原版 prefab 的 m_damages 全 0 时才用
        // 0 火球杖=火 / 1 冰锥杖=冰 / 2 雷电杖=雷 / 3 集束杖=火 / 4 霜球杖=冰 / 5 雷血杖=雷 / 6 唤灵杖=雷（主伤，避开活体怪对纯 Spirit 免疫 0 伤）
        private static readonly string[] StaffFallback =
        {
            Fire, Frost, Lightning, Fire, Frost, Lightning, Lightning
        };

        // 原版 m_damages 全 0 的双手/器械兜底（W19 巨剑=斩、W20 战斧=斩、W21 巨锤=钝）
        private static readonly string[] TwoHandedFallback =
        {
            Slash, Slash, Blunt
        };

        // 8 个伤害口径的权重快照（用于把 HitData.DamageTypes 搬进纯逻辑层）
        // S9a（B08/B09，2026-12-17）：另带「工具分量」ChopValue / PickaxeValue 独立通道——
        //   原版斧 prefab 的 m_damages = slash + chop、镐 = pierce + pickaxe；树只吃 chop、矿只吃 pickaxe。
        //   MainDamageType 仍只看 8 口径（工具分量不是「主伤类型」，不得改变主类型判据）。
        //   构造器末尾两个参数带默认值 0 ⇒ 既有 8 参调用点（含测试）逐字不变、语义不变。
        public readonly struct DamageVector
        {
            public readonly float BluntValue;
            public readonly float SlashValue;
            public readonly float PierceValue;
            public readonly float FireValue;
            public readonly float FrostValue;
            public readonly float PoisonValue;
            public readonly float LightningValue;
            public readonly float SpiritValue;
            // 工具分量（砍击 / 镐击）：独立通道，不参与 MainDamageType 判定
            public readonly float ChopValue;
            public readonly float PickaxeValue;

            public DamageVector(float blunt, float slash, float pierce, float fire, float frost, float poison, float lightning, float spirit,
                float chop = 0f, float pickaxe = 0f)
            {
                BluntValue = blunt;
                SlashValue = slash;
                PierceValue = pierce;
                FireValue = fire;
                FrostValue = frost;
                PoisonValue = poison;
                LightningValue = lightning;
                SpiritValue = spirit;
                ChopValue = chop;
                PickaxeValue = pickaxe;
            }

            public static DamageVector Empty
            {
                get { return new DamageVector(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f); }
            }

            // 8 口径合计（既有语义不动：不含工具分量）
            public float Total
            {
                get { return BluntValue + SlashValue + PierceValue + FireValue + FrostValue + PoisonValue + LightningValue + SpiritValue; }
            }

            // 工具分量合计（砍击 + 镐击），与 Total 分账；面板 GetTotalDamage 会把两者都算进去（原版口径）
            public float ToolTotal
            {
                get { return ChopValue + PickaxeValue; }
            }
        }

        public static bool IsKnownDamageType(string damageType)
        {
            if (string.IsNullOrEmpty(damageType)) return false;
            switch (damageType)
            {
                case Blunt:
                case Slash:
                case Pierce:
                case Fire:
                case Frost:
                case Poison:
                case Lightning:
                case Spirit:
                    return true;
                default:
                    return false;
            }
        }

        // 取权重最大的伤害口径；全部 <= 0 时返回 None（Bug #7：不再默认返回 "slash"）
        // 同值并列时按 blunt → slash → pierce → fire → frost → poison → lightning → spirit 的固定顺序取先出现的
        public static string MainDamageType(DamageVector d)
        {
            float best = 0f;
            string bestType = None;
            if (d.BluntValue > best) { best = d.BluntValue; bestType = Blunt; }
            if (d.SlashValue > best) { best = d.SlashValue; bestType = Slash; }
            if (d.PierceValue > best) { best = d.PierceValue; bestType = Pierce; }
            if (d.FireValue > best) { best = d.FireValue; bestType = Fire; }
            if (d.FrostValue > best) { best = d.FrostValue; bestType = Frost; }
            if (d.PoisonValue > best) { best = d.PoisonValue; bestType = Poison; }
            if (d.LightningValue > best) { best = d.LightningValue; bestType = Lightning; }
            if (d.SpiritValue > best) { best = d.SpiritValue; bestType = Spirit; }
            return bestType;
        }

        public static bool IsStaffSoul(string soulId)
        {
            return soulId == "W10";
        }

        // 原版 prefab 伤害全 0 时的兜底：W10 按档位给元素/灵魂系，W19~W21 给物理系；其余返回 None
        public static string FallbackDamageType(string soulId, int tierIndex)
        {
            if (string.IsNullOrEmpty(soulId)) return None;
            if (IsStaffSoul(soulId))
            {
                int i = Math.Clamp(tierIndex, 0, StaffFallback.Length - 1);
                return StaffFallback[i];
            }
            if (soulId == "W19") return TwoHandedFallback[0];
            if (soulId == "W20") return TwoHandedFallback[1];
            if (soulId == "W21") return TwoHandedFallback[2];
            return None;
        }

        // 最终主伤类型：原版识别到的优先，识别不到（全 0）再走武魂兜底
        public static string ResolveDamageType(string detectedDamageType, string soulId, int tierIndex)
        {
            if (IsKnownDamageType(detectedDamageType)) return detectedDamageType;
            return FallbackDamageType(soulId, tierIndex);
        }

        // 把「主伤类型 + 数值」还原成 8 口径快照
        public static DamageVector ToVector(string damageType, float amount)
        {
            if (amount <= 0f) return DamageVector.Empty;
            switch (damageType)
            {
                case Blunt: return new DamageVector(amount, 0f, 0f, 0f, 0f, 0f, 0f, 0f);
                case Slash: return new DamageVector(0f, amount, 0f, 0f, 0f, 0f, 0f, 0f);
                case Pierce: return new DamageVector(0f, 0f, amount, 0f, 0f, 0f, 0f, 0f);
                case Fire: return new DamageVector(0f, 0f, 0f, amount, 0f, 0f, 0f, 0f);
                case Frost: return new DamageVector(0f, 0f, 0f, 0f, amount, 0f, 0f, 0f);
                case Poison: return new DamageVector(0f, 0f, 0f, 0f, 0f, amount, 0f, 0f);
                case Lightning: return new DamageVector(0f, 0f, 0f, 0f, 0f, 0f, amount, 0f);
                case Spirit: return new DamageVector(0f, 0f, 0f, 0f, 0f, 0f, 0f, amount);
                default: return DamageVector.Empty;
            }
        }

        public static bool IsFoodUtilitySoul(string soulId)
        {
            return string.Equals(soulId, "W22", StringComparison.Ordinal);
        }

        public static bool ShouldAutoEquipOnSummon(string soulId)
        {
            return !IsFoodUtilitySoul(soulId);
        }

        // 构造器武魂面板伤害向量：
        // W22 灵肴鼎为非战斗食物系器武魂，始终零平砍伤害；
        // W10 第 7 档 StaffSpiritCaller 原版 m_damages 全 0，且 Valheim 中活体怪对纯 Spirit 免疫（0 伤），
        // 因此为其分配「80% 雷电主伤 + 20% 精神添头」（若原版检测到纯 Spirit 也同样升级为主伤+精神），
        // 既不被误判为 slash 斩击，打灰矮人/靶怪/野猪等活体怪也必有稳定非零伤害，同时保留唤灵杖精神特性。
        public static DamageVector BuildWeaponDamageVector(string detectedDamageType, string soulId, int tierIndex, float totalAmount,
            float sourceChop = 0f, float sourcePickaxe = 0f)
        {
            if (totalAmount <= 0f || IsFoodUtilitySoul(soulId)) return DamageVector.Empty;
            // S9a（B08/B09，方案 B）：源 prefab 自身带 chop / pickaxe（> 0）⇒ 额外补一份「等值工具分量」
            //   · 原 8 口径主伤分量（= 配置伤害 D）一个数都不动；
            //   · 对 chop/pickaxe 抗性为 Ignore(4) 的普通生物与全部世界 Boss：工具分量被归零 ⇒ 总伤逐点不变；
            //   · 树只吃 chop、矿只吃 pickaxe ⇒ 砍树/挖矿恢复满额；
            //   · 源 prefab 不带工具分量（两值 <= 0）⇒ 不凭空造工具分量（返回 0）。
            float chop = sourceChop > 0f ? totalAmount : 0f;
            float pickaxe = sourcePickaxe > 0f ? totalAmount : 0f;
            bool isLastStaffTier = IsStaffSoul(soulId) && tierIndex >= StaffFallback.Length - 1;
            bool isPureSpirit = string.Equals(detectedDamageType, Spirit, StringComparison.Ordinal);
            if (IsStaffSoul(soulId) && ((string.IsNullOrEmpty(detectedDamageType) && isLastStaffTier) || isPureSpirit))
            {
                float primary = totalAmount * 0.8f;
                float spirit = totalAmount - primary;
                return new DamageVector(0f, 0f, 0f, 0f, 0f, 0f, primary, spirit, chop, pickaxe);
            }
            string resolved = ResolveDamageType(detectedDamageType, soulId, tierIndex);
            return WithToolComponents(ToVector(resolved, totalAmount), chop, pickaxe);
        }

        // 在既有 8 口径向量上附加工具分量（保持原分量逐字不动）；两者都为 0 时原样返回。
        private static DamageVector WithToolComponents(DamageVector v, float chop, float pickaxe)
        {
            if (chop <= 0f && pickaxe <= 0f) return v;
            return new DamageVector(v.BluntValue, v.SlashValue, v.PierceValue, v.FireValue, v.FrostValue, v.PoisonValue,
                v.LightningValue, v.SpiritValue, chop, pickaxe);
        }

        // 双臂/双手武器面板倍率：固定部分 + 成长部分 × growth_mult，再整体乘 base_panel_mult
        // 例：W19~W21 的 base 1.35× / growth 1.25×（data/wuhun.csv）
        public static float ScaleDamage(float flatPart, float growthPart, float basePanelMult, float growthMult)
        {
            float baseMult = basePanelMult > 0f ? basePanelMult : 1f;
            float growMult = growthMult > 0f ? growthMult : 1f;
            float total = flatPart + growthPart * growMult;
            if (total < 0f) total = 0f;
            return total * baseMult;
        }

        // ============================================================================================
        // 魂武武器品质随等级（尘 2026-12-20 拍板「做吧 +10%」）
        //
        // 品质 = 1 + min(3, max(0, level) / 10)：Lv1~9→1 / Lv10~19→2 / Lv20~29→3 / Lv30+→4（封顶）。
        // 每 +1 品质 = 该魂武的公式面板 ×1.1（品质 q 倍率 = 1 + 0.10×(q−1)；品 4 = ×1.3，总涨幅 +30%）。
        // 与档位 prefab 无关（木剑武魂、金剑武魂同一规则）；不使用原版 m_damagesPerLevel
        // （尘已否决：木剑 +1/级会变最垃圾）。
        // ============================================================================================
        public const int WeaponMaxQuality = 4;
        public const float WeaponQualityDamageStep = 0.10f;

        // 等级 → 品质（1→4 封顶）：Lv0/1/9→1，Lv10/19→2，Lv20/29→3，Lv30/100→4
        public static int WeaponQualityForLevel(int level)
        {
            int lv = level > 0 ? level : 0;
            return 1 + Math.Min(WeaponMaxQuality - 1, lv / 10);
        }

        // 品质 → 公式面板倍率：夹紧 [1, WeaponMaxQuality]，1 + 0.10×(q−1)（品 1→1.0，品 4→1.3）
        public static float WeaponQualityDamageMultiplier(int quality)
        {
            int q = Math.Clamp(quality, 1, WeaponMaxQuality);
            return 1f + WeaponQualityDamageStep * (q - 1);
        }

        // 品质随等级适用判定（单源）：2026-12-20 尘拍板「护甲和盾都套上」——
        // 器武魂武器、盾 W18（ApplySoulStats 盾分支：格挡值 × 品质倍率）、护甲 W11~W13
        // （ApplySoulArmorStats：护甲值 × 品质倍率）一律适用；仍排除 W22 灵肴鼎（无攻击/无格挡）、空 soulId。
        // isShieldItemType 仅为调用点可读性与签名兼容保留：盾类物品类型自本口径起不再排除。
        public static bool WeaponQualityApplies(string soulId, bool isShieldItemType)
        {
            if (string.IsNullOrEmpty(soulId)) return false;
            if (IsFoodUtilitySoul(soulId)) return false;
            if (string.Equals(soulId, "W22", StringComparison.Ordinal)) return false;
            return true;
        }
    }
}
