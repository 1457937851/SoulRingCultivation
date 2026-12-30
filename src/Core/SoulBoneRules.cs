using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // 魂骨 6 部位独立装备栏数据结构：head/torso/armL/armR/legL/legR
    public class BoneEntry
    {
        public string Slot;      // head / torso / armL / armR / legL / legR
        public int Year;
        public string Affix = "";
        // 2026-12-30 拍板：装备态也要带上「来源怪物 token」（同源 3 件套判据）与「自带被动 skill_id」（5% 魂骨被动）。
        // 两者都源自魂骨物品 customData（dd_bone_src / dd_bone_passive），融合时由 AbsorbBone 抄进来；
        // 旧档无这两列 ⇒ 空串（解析缺列回落 ""，行为与旧版一致）。
        public string Source = "";
        public string Passive = "";

        public string SlotName
        {
            get { return SoulBoneRules.SlotName(Slot); }
        }

        public float CalcHpPct(float baseV = 4f, float perYear = 0.00025f)
        {
            return SoulBoneRules.SlotHp(Slot) * baseV / 4f + Math.Min(20f, Year * perYear);
        }

        public float CalcDmgPct(float baseV = 3f, float perYear = 0.00017f)
        {
            return SoulBoneRules.SlotDmg(Slot) * baseV / 3f + Math.Min(16f, Year * perYear);
        }

        public float HpPct
        {
            get
            {
                float baseV = SoulBoneRules.HpBaseReader != null ? SoulBoneRules.HpBaseReader() : 4f;
                float perYear = SoulBoneRules.HpPerYearReader != null ? SoulBoneRules.HpPerYearReader() : 0.00025f;
                return CalcHpPct(baseV, perYear);
            }
        }

        public float DmgPct
        {
            get
            {
                float baseV = SoulBoneRules.DmgBaseReader != null ? SoulBoneRules.DmgBaseReader() : 3f;
                float perYear = SoulBoneRules.DmgPerYearReader != null ? SoulBoneRules.DmgPerYearReader() : 0.00017f;
                return CalcDmgPct(baseV, perYear);
            }
        }
    }

    public static class SoulBoneRules
    {
        public static readonly string[] Slots = { "head", "torso", "armL", "armR", "legL", "legR" };
        public static readonly string[] SlotNames = { "头骨", "躯干骨", "左臂骨", "右臂骨", "左腿骨", "右腿骨" };

        // 由插件配置层在启动时注入实时读取器；离线测试保持默认数值
        public static Func<float> HpBaseReader;
        public static Func<float> HpPerYearReader;
        public static Func<float> DmgBaseReader;
        public static Func<float> DmgPerYearReader;

        public static string SlotName(string slot)
        {
            for (int i = 0; i < Slots.Length; i++) if (Slots[i] == slot) return L.T("slot_" + slot);
            return slot;
        }

        public static float SlotHp(string slot)
        {
            switch (slot)
            {
                case "head": return 6f;   // 头骨偏生命
                case "torso": return 4f;  // 躯干骨偏防御
                case "armL": return 2f;
                case "armR": return 2f;
                case "legL": return 3f;
                case "legR": return 3f;
            }
            return 2f;
        }

        public static float SlotDmg(string slot)
        {
            switch (slot)
            {
                case "head": return 1f;
                case "torso": return 2f;
                case "armL": return 5f;   // 臂骨偏攻击
                case "armR": return 5f;
                case "legL": return 2f;
                case "legR": return 2f;
            }
            return 2f;
        }

        public static List<BoneEntry> Parse(string csv)
        {
            var list = new List<BoneEntry>();
            if (string.IsNullOrEmpty(csv)) return list;
            var parts = SoulSaveCodec.SplitRaw(csv, ';');
            for (int i = 0; i < parts.Count; i++)
            {
                if (string.IsNullOrEmpty(parts[i])) continue;
                var f = SoulSaveCodec.SplitEscaped(parts[i], ':');
                if (f.Count < 2) continue;
                var b = new BoneEntry();
                b.Slot = f[0];
                int y;
                b.Year = int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out y) ? y : 0;
                b.Affix = f.Count > 2 ? f[2] : "";
                // 第 4/5 列可选（旧档只有 3 列）：缺列 = 空串（不猜、不报错）
                b.Source = f.Count > 3 ? f[3] : "";
                b.Passive = f.Count > 4 ? f[4] : "";
                if (b.Year > 0) list.Add(b);
            }
            return list;
        }

        public static string Save(List<BoneEntry> list)
        {
            if (list == null || list.Count == 0) return "";
            var parts = new List<string>(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                string row = SoulSaveCodec.EscapeFieldPreserveComma(list[i].Slot)
                    + ":" + list[i].Year.ToString(CultureInfo.InvariantCulture)
                    + ":" + SoulSaveCodec.EscapeFieldPreserveComma(list[i].Affix);
                // Source / Passive 只在非空时追加（空则整列不写 ⇒ 旧 3 列格式逐字节不变；
                // Passive 非空而 Source 空时必须先补一个空 Source 占位列，否则列会错位）。
                bool hasSource = !string.IsNullOrEmpty(list[i].Source);
                bool hasPassive = !string.IsNullOrEmpty(list[i].Passive);
                if (hasSource || hasPassive)
                {
                    row += ":" + SoulSaveCodec.EscapeFieldPreserveComma(list[i].Source ?? "");
                    if (hasPassive) row += ":" + SoulSaveCodec.EscapeFieldPreserveComma(list[i].Passive);
                }
                parts.Add(row);
            }
            return string.Join(";", parts.ToArray());
        }

        public static BoneEntry Get(List<BoneEntry> list, string slot)
        {
            if (list == null) return null;
            for (int i = 0; i < list.Count; i++) if (list[i].Slot == slot) return list[i];
            return null;
        }

        public static float TotalHp(List<BoneEntry> list)
        {
            if (list == null) return 0f;
            float v = 0f;
            for (int i = 0; i < list.Count; i++) v += list[i].HpPct;
            return v;
        }

        public static float TotalDmg(List<BoneEntry> list)
        {
            if (list == null) return 0f;
            float v = 0f;
            for (int i = 0; i < list.Count; i++) v += list[i].DmgPct;
            return v;
        }

        public static float TotalHp(List<BoneEntry> list, float baseV, float perYear)
        {
            if (list == null) return 0f;
            float v = 0f;
            for (int i = 0; i < list.Count; i++) v += list[i].CalcHpPct(baseV, perYear);
            return v;
        }

        public static float TotalDmg(List<BoneEntry> list, float baseV, float perYear)
        {
            if (list == null) return 0f;
            float v = 0f;
            for (int i = 0; i < list.Count; i++) v += list[i].CalcDmgPct(baseV, perYear);
            return v;
        }
    }
}
