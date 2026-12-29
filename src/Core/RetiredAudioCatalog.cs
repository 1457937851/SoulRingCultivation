using System;

namespace DouluoDalu
{
    /// <summary>
    /// 退役零引用技能音效白名单的**唯一真源**（2026-12-24 兽/首领音效批）。
    /// 背景：B01~B28 与 S01~S08 的 324 条主动表现行改用原版 prefab 音效键（`sfx_*` / `Enemy_*`）后，
    /// 原来只被这些行引用的 10 个自建 `.wav` 变成零引用；文件保留在 `data/Sounds/`（旧存档/玩家演出覆盖层
    /// 可能仍引用旧 `file:*.wav` 键，删文件会让旧引用静默缺件），登记为合法零引用退役件。
    /// 与 <see cref="PlaceholderAudioCatalog"/> / <see cref="MorphAudioCatalog"/> / <see cref="EventAudioCatalog"/> 同范式：
    ///  1. Gate c 孤儿检测与 xUnit 双向零遗漏门并入本清单（盘面存在即合法，不报孤儿）；
    ///  2. 反向门禁：清单内每个文件必须真实存在于 `data/Sounds/`（防误删后清单悬空）。
    /// 顺序不敏感；禁止把表现表仍在引用的 `.wav` 登记进这里。
    /// </summary>
    public static class RetiredAudioCatalog
    {
        public static readonly string[] RetiredSoundFiles =
        {
            "beast_bite.wav",
            "beast_claw.wav",
            "bow_release.wav",
            "hit_blunt_heavy.wav",
            "hit_slash_heavy.wav",
            "impact_fire.wav",
            "impact_frost.wav",
            "impact_lightning.wav",
            "impact_poison.wav",
            "seal_ward.wav"
        };

        /// <summary>是否为本白名单声明的退役零引用音效文件（忽略大小写）。</summary>
        public static bool IsRetiredSoundFile(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return false;
            for (int i = 0; i < RetiredSoundFiles.Length; i++)
            {
                if (string.Equals(fileName, RetiredSoundFiles[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}
