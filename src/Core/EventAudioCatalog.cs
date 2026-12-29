using System;

namespace DouluoDalu
{
    /// <summary>
    /// 非技能事件音效白名单的**唯一真源**（2026-12-19 升级音效接入）。
    /// 这些 `.wav` 不被 `data/skill_presentation.csv` 引用（由宿主代码在事件时机直接 `SkillSounds.PlayFile` 播放，
    /// 例如升级回调 `SoulState.OnLevelUp` 播 `levelup_fanfare.wav`），因此：
    ///  1. Gate c 孤儿检测把本清单并入非技能音效合法白名单并集（盘面存在即合法，不报孤儿）；
    ///  2. Gate c 反向门禁：清单内每个文件必须真实存在于 `data/Sounds/` 且通过 16-bit PCM 头部校验
    ///     （防误删文件导致运行时 `SkillSounds.PlayFile` 静默无声）。
    /// 与 <see cref="MorphAudioCatalog"/> 同为「代码直播、不经表现表」的合法性来源，但两者语义独立：
    /// 变身音效（morph_truebody.wav）走单声道短音规范；升级音效是立体声 1.90s 成品乐句（H 版：从原 3.40s 的 1.50s
    /// 切到结尾 + 0.10s 渐入 / 0.90s 起缓降到尾，不变速不变音高，335204 字节），不套用技能音效的
    /// 单声道 / 0.95s / 峰值门，只要求是 16-bit PCM WAV 容器。
    /// 顺序不敏感，禁止把技能表现表已引用的 `.wav` 重复登记进这里（否则双口径漂移）。
    /// </summary>
    public static class EventAudioCatalog
    {
        public static readonly string[] EventSoundFiles =
        {
            "levelup_fanfare.wav"
        };

        /// <summary>是否为本白名单声明的事件音效文件（忽略大小写）。</summary>
        public static bool IsEventSoundFile(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return false;
            for (int i = 0; i < EventSoundFiles.Length; i++)
            {
                if (string.Equals(fileName, EventSoundFiles[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}
