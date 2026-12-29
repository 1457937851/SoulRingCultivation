using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    public static partial class Affix
    {
        public static List<string> Roll(int year, bool elite)
        {
            string tierSpec = DouluoPlugin.CfgAffixTiers != null ? DouluoPlugin.CfgAffixTiers.Value : DefaultTierSpec;
            string eliteSpec = DouluoPlugin.CfgAffixElite != null ? DouluoPlugin.CfgAffixElite.Value : DefaultEliteSpec;
            int maxAffixes = DouluoPlugin.CfgAffixMax != null ? DouluoPlugin.CfgAffixMax.Value : MaxAffixCap;
            string tierCapSpec = DouluoPlugin.CfgAffixTierCaps != null ? DouluoPlugin.CfgAffixTierCaps.Value : DefaultTierCapSpec;
            return Roll(year, elite, (min, max) => UnityEngine.Random.Range(min, max), tierSpec, eliteSpec, maxAffixes, tierCapSpec);
        }
    }
}
