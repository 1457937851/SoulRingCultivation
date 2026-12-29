using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-03 ui 资源选择器纯内核（零 UnityEngine / 零 IO）。
    // 供 UI（PresentationResourcePicker / PresentationTuningPanel）与 xUnit 共用：
    //   · 筛选 = 白名单内 分类 + 搜索（动画白名单唯一真源仍是 PresentationResourceCatalog.CastTriggerNames，
    //     生物动画不在名单、天然不出现；音效由 UI 传入已收集的 sfx_*/fx_* prefab 名）；
    //   · 空串语义 none（记债①处置）：写 "none" 表达「无/不播」，不写空串（空串在解析器里=默认动作）。
    //   · 演出侧预算（G28）：动画 / 音效 / 特效 数量计数，超阈值红字可存非硬拦截（消费 05 核心展示）。
    // ============================================================================================

    /// <summary>演出侧预算计数（G28：动画 / 音效 / 特效 数量，超阈值红字可存）。</summary>
    public sealed class PresentationBudgetCount
    {
        public int Anim;
        public int Sound;
        public int Vfx;
        public int Threshold;

        public int Total { get { return Anim + Sound + Vfx; } }
        public bool Over { get { return Total > Threshold; } }
    }

    public static class PresentationPicker
    {
        /// <summary>演出侧预算阈值：动画 / 音效 / 特效 各计 1（上限 3），超过 2 面（三面全齐）即红字提示可保存。</summary>
        public const int DefaultBudgetThreshold = 2;

        // ---------------- 筛选（白名单内 分类 + 搜索） ----------------

        /// <summary>人形施法 Trigger 列表（白名单内）按分类 + 搜索过滤；返回确定性顺序（白名单顺序）。</summary>
        public static List<string> FilterAnimTriggers(int category, string search)
        {
            var list = new List<string>();
            var names = PresentationResourceCatalog.CastTriggerNames;
            for (int i = 0; i < names.Count; i++)
            {
                string n = names[i];
                if (category != 0 && PresentationResourceCatalog.CategorizeAnim(n) != category) continue;
                if (!string.IsNullOrEmpty(search) && n.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                list.Add(n);
            }
            return list;
        }

        /// <summary>音效 prefab 名列表按分类 + 搜索过滤（大小写不敏感排序后返回）。</summary>
        public static List<string> FilterSounds(IEnumerable<string> prefabNames, int category, string search)
        {
            var list = new List<string>();
            if (prefabNames == null) return list;
            foreach (string raw in prefabNames)
            {
                if (string.IsNullOrEmpty(raw)) continue;
                string n = raw;
                if (category != 0 && PresentationResourceCatalog.CategorizeSound(n) != category) continue;
                if (!string.IsNullOrEmpty(search) && n.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                list.Add(n);
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        /// <summary>VFX 24 类预设按搜索过滤（保持 VfxPresetNames 顺序，供点选列表）。</summary>
        public static List<string> FilterVfx(string search)
        {
            var list = new List<string>();
            var names = PresentationResourceCatalog.VfxPresetNames;
            for (int i = 0; i < names.Count; i++)
            {
                string n = names[i];
                if (!string.IsNullOrEmpty(search) && n.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                list.Add(n);
            }
            return list;
        }

        // ---------------- 空串语义 none（记债①处置） ----------------

        /// <summary>动作编排空串 → "none"（明确不播动画），否则 trim 原样返回。</summary>
        public static string AnimSpecOrNone(string animSpec)
        {
            return string.IsNullOrWhiteSpace(animSpec) ? "none" : animSpec.Trim();
        }

        /// <summary>音效键空串 → "none"（明确静音），否则 trim 原样返回。</summary>
        public static string SoundKeyOrNone(string soundKey)
        {
            return string.IsNullOrWhiteSpace(soundKey) ? "none" : soundKey.Trim();
        }

        // ---------------- 演出侧预算（G28） ----------------

        /// <summary>演出侧预算计数：动画 / 音效 / 特效 各计 1（none / 空 = 不计）。</summary>
        public static PresentationBudgetCount CountPresentation(string animSpec, string soundKey, string vfxPreset)
        {
            var c = new PresentationBudgetCount { Threshold = DefaultBudgetThreshold };
            string anim = AnimSpecOrNone(animSpec);
            string snd = SoundKeyOrNone(soundKey);
            string vfx = vfxPreset == null ? "" : vfxPreset.Trim();
            if (!string.Equals(anim, "none", StringComparison.OrdinalIgnoreCase)) c.Anim = 1;
            if (!string.Equals(snd, "none", StringComparison.OrdinalIgnoreCase)) c.Sound = 1;
            if (vfx.Length > 0 && !string.Equals(vfx, "none", StringComparison.OrdinalIgnoreCase)) c.Vfx = 1;
            return c;
        }

        /// <summary>演出侧预算人话口径（UI 拼上超预算红字；纯函数，xUnit 直接断言）。</summary>
        public static string DescribeBudget(PresentationBudgetCount c)
        {
            if (c == null) return "";
            return "演出 动画" + c.Anim + " / 音效" + c.Sound + " / 特效" + c.Vfx
                + "（阈值 " + c.Threshold + "）";
        }
    }
}
