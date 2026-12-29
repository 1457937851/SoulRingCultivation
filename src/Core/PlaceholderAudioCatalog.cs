using System;

namespace DouluoDalu
{
    /// <summary>
    /// 零引用占位音效白名单的**唯一真源**（2026-12-24 器武魂音效批）。
    /// `silence.wav`（mono 44100Hz 16-bit 0.1s 全零占位）原本被 181 条 W 主动表现行引用；
    /// 本批给全部 W 主动行配上真实音效后，它不再被任何表现行引用，但文件仍保留在 `data/Sounds/`
    /// （历史回溯 / 探针占位），因此与 <see cref="MorphAudioCatalog"/> / <see cref="EventAudioCatalog"/> 并列登记为
    /// 「合法零引用占位」。与它们一样：
    ///  1. Gate c 孤儿检测与 xUnit 双向零遗漏门必须并入本清单（盘面存在即合法，不报孤儿）；
    ///  2. 反向门禁：清单内每个文件必须真实存在于 `data/Sounds/`（防误删后清单变成悬空白名单）。
    /// 顺序不敏感；禁止把表现表已引用的 `.wav` 重复登记进这里。
    /// </summary>
    public static class PlaceholderAudioCatalog
    {
        public static readonly string[] PlaceholderSoundFiles =
        {
            "silence.wav"
        };

        /// <summary>是否为本白名单声明的零引用占位音效文件（忽略大小写）。</summary>
        public static bool IsPlaceholderSoundFile(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return false;
            for (int i = 0; i < PlaceholderSoundFiles.Length; i++)
            {
                if (string.Equals(fileName, PlaceholderSoundFiles[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}
