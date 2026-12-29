using System;
using System.IO;

namespace DouluoDalu
{
    public static partial class WuhunData
    {
        static partial void LoadFromHostCsv()
        {
            try
            {
                string path;
                if (DataPaths.TryResolveDataFile("wuhun.csv", "Wuhun", out path))
                {
                    var loaded = ParseCsvLines(File.ReadAllLines(path));
                    if (loaded.Count >= 40)
                    {
                        All = loaded;
                        DouluoPlugin.Log.LogInfo("Wuhun data loaded from csv: " + loaded.Count);
                    }
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("Wuhun csv load failed, using embedded: " + e.Message);
            }
        }

        // category: "random"（低权重含 Boss）/ "beast" / "weapon"；其余按全部
        public static WuhunDef Roll(string category)
        {
            return Roll(category, () => UnityEngine.Random.value, count => UnityEngine.Random.Range(0, count));
        }
    }
}
