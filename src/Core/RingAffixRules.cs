using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    public sealed class RingAffixBonus
    {
        public float HpPct;
        public float DmgPct;
        public float PhysiqueBonus;
        public float ResBlunt;
        public float ResSlash;
        public float ResPierce;
        public float ResChop;
        public float ResFire;
        public float ResFrost;
        public float ResLightning;
        public float ResPoison;
    }

    public static class RingAffixCalculator
    {
        public const float MaxPhysiqueBonus = 0.5f;
        public const float PhysiqueStep = 0.05f;

        public static RingAffixBonus Compute(
            IReadOnlyList<AbsorbedRingRecord> rings,
            float resistCapPct = 60f,
            Func<string, AffixDef> affixLookup = null)
        {
            var result = new RingAffixBonus();
            if (rings == null || rings.Count == 0) return result;

            Func<string, AffixDef> lookup = affixLookup ?? Affix.ById;
            float resCap = BalanceClampRules.ResistCapPct(resistCapPct);

            var ordered = new List<AbsorbedRingRecord>(rings.Count);
            for (int i = 0; i < rings.Count; i++)
            {
                if (rings[i] != null) ordered.Add(rings[i]);
            }
            ordered.Sort((a, b) => a.Slot.CompareTo(b.Slot));

            for (int i = 0; i < ordered.Count; i++)
            {
                var ring = ordered[i];
                if (ring.AffixIds == null) continue;
                for (int k = 0; k < ring.AffixIds.Count; k++)
                {
                    var def = lookup(ring.AffixIds[k]);
                    if (def == null) continue;
                    result.HpPct += def.RingHp;
                    result.DmgPct += def.RingDmg;
                    if (def.Physique)
                        result.PhysiqueBonus = Math.Min(MaxPhysiqueBonus, result.PhysiqueBonus + PhysiqueStep);
                    if (!string.IsNullOrEmpty(def.ResType) && def.ResPct > 0f)
                        AddResistance(result, def.ResType, def.ResPct, resCap);
                }
            }
            return result;
        }

        private static void AddResistance(RingAffixBonus bonus, string type, float pct, float cap)
        {
            switch (type)
            {
                case "blunt": bonus.ResBlunt = Math.Min(cap, bonus.ResBlunt + pct); break;
                case "slash": bonus.ResSlash = Math.Min(cap, bonus.ResSlash + pct); break;
                case "pierce": bonus.ResPierce = Math.Min(cap, bonus.ResPierce + pct); break;
                case "chop": bonus.ResChop = Math.Min(cap, bonus.ResChop + pct); break;
                case "fire": bonus.ResFire = Math.Min(cap, bonus.ResFire + pct); break;
                case "frost": bonus.ResFrost = Math.Min(cap, bonus.ResFrost + pct); break;
                case "lightning": bonus.ResLightning = Math.Min(cap, bonus.ResLightning + pct); break;
                case "poison": bonus.ResPoison = Math.Min(cap, bonus.ResPoison + pct); break;
            }
        }
    }
}
