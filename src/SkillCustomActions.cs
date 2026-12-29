using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // 技能动作/效果覆盖表：插件侧文件加载壳，纯解析逻辑位于 Core/SkillActionParser.cs
    //
    // 数据源（唯一真源，M2）：Data/skill_presentation.csv —— 按 skill_id 直查 anim_spec / effect_text。
    // 旧 Data/skill_actions.csv（wuhunId|skillName 覆盖）已随工单 12 随旧五表一起退役。
    //
    // 对外仍保持 (wid, name) 入口不变（20 定制技、引导组件、控制台命令都这么调）；
    // 内部先用活目录把 (wid, name) 换成规范 skill_id，再去查表现表——这样工单 09 改名后的技能照样命中。
    public static class SkillCustomActions
    {
        // 表现表：规范 skill_id（W01_A01）
        private static readonly Dictionary<string, DdActionSpec> s_presentationActions =
            new Dictionary<string, DdActionSpec>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> s_presentationEffects =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static bool s_loaded;

        public static void EnsureLoaded()
        {
            if (s_loaded) return;
            s_loaded = true;
            LoadPresentation();
        }

        public static void Reload()
        {
            s_loaded = false;
            s_presentationActions.Clear();
            s_presentationEffects.Clear();
            SkillPresentationRuntime.Reload();
            EnsureLoaded();
        }

        public static bool HasAction(string wid, string name)
        {
            return GetAction(wid, name) != null;
        }

        public static DdActionSpec GetAction(string wid, string name)
        {
            EnsureLoaded();

            // 候选键单源：拆旁路后 ResolveSkillId 只返池内真实 id（带变体后缀），字典键却是行 id（基 id）
            // => 必须经 PresentationKeyCandidates 剥后缀，否则 6 个按名调用点全退化成 null。
            IReadOnlyList<string> keys = SkillIdFormat.PresentationKeyCandidates(ResolveSkillId(wid, name));
            for (int i = 0; i < keys.Count; i++)
            {
                DdActionSpec pres;
                if (s_presentationActions.TryGetValue(keys[i], out pres) && pres != null) return pres;
            }
            return null;
        }

        public static string GetEffectText(string wid, string name)
        {
            EnsureLoaded();

            // 与 GetAction 同一份候选口径（禁第二份判据）
            IReadOnlyList<string> keys = SkillIdFormat.PresentationKeyCandidates(ResolveSkillId(wid, name));
            for (int i = 0; i < keys.Count; i++)
            {
                string pres;
                if (s_presentationEffects.TryGetValue(keys[i], out pres) && !string.IsNullOrEmpty(pres)) return pres;
            }
            return "";
        }

        public static int Count { get { EnsureLoaded(); return s_presentationActions.Count; } }

        public static DdActionSpec Parse(string spec)
        {
            return SkillActionParser.Parse(spec);
        }

        // (武魂, 技能名) → 池内真实 skill_id：只归一化，**不再按 武魂+类型+槽位 重建**（S2 拆旁路）。
        // 重建会把 W04_A09a/b/c/d 全压成 W04_A09，而库内有 19 组同名变体（全名「元素之矛」等），
        // 命中顺序决定表现 = 「看着对、偶发串」。剥后缀职责已单源到 SkillIdFormat.PresentationKeyCandidates
        // （由本文件 GetAction / GetEffectText 调用），本函数只回答「池内是哪一条」。
        private static string ResolveSkillId(string wid, string name)
        {
            if (string.IsNullOrEmpty(wid) || string.IsNullOrEmpty(name)) return "";
            List<SkillDef> pool = SkillSystem.PoolOf(wid);
            if (pool == null)
            {
                // 活目录还没装（前几个 tick 就会有人查动作）时补一次；EnsureLoaded 自身幂等
                SkillSystem.EnsureLoaded();
                pool = SkillSystem.PoolOf(wid);
            }
            if (pool == null) return "";
            for (int i = 0; i < pool.Count; i++)
            {
                SkillDef def = pool[i];
                if (def == null || !string.Equals(def.Name, name, StringComparison.Ordinal)) continue;
                return SkillIdFormat.Normalize(def.SkillId);
            }
            return "";
        }

        private static void LoadPresentation()
        {
            IReadOnlyDictionary<string, SkillPresentationRowV2> rows = SkillPresentationRuntime.Rows;
            if (rows.Count == 0) return;

            foreach (KeyValuePair<string, SkillPresentationRowV2> kv in rows)
            {
                SkillPresentationRowV2 row = kv.Value;
                if (row == null) continue;
                if (!string.IsNullOrEmpty(row.AnimSpec))
                {
                    s_presentationActions[kv.Key] = SkillActionParser.Parse(row.AnimSpec);
                }
                if (!string.IsNullOrEmpty(row.EffectText))
                {
                    s_presentationEffects[kv.Key] = row.EffectText;
                }
            }

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[Actions] loaded " + s_presentationActions.Count + " anim_spec row(s) from " + SkillPresentationRuntime.FileName);
            }
        }
    }
}
