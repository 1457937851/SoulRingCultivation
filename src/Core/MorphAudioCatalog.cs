using System;

namespace DouluoDalu
{
    /// <summary>
    /// 非技能通用变身音效白名单的**唯一真源**（m4-02 切片 C1 收口）。
    /// 这个 `.wav` 不被 `data/skill_presentation.csv` 引用（武魂真身走代码直播，不经技能音效表），
    /// 因此：
    ///  1. Gate c 孤儿检测把本清单并入合法白名单并集（盘面存在即合法，不报孤儿）；
    ///  2. Gate c 反向门禁：清单内每个文件必须真实存在于 `data/Sounds/` 且通过 16-bit PCM 头部校验
    ///     （防未来误删文件导致运行时 `SkillSounds.PlayFile` 静默无声）；
    ///  3. 运行时播放方为 `SkillSystem.TrueBody`（武魂真身）的本地仪式感路径。
    ///   （morph_partial.wav 附体仪式声已在 M7-05 精修 r1 让位怪物吼叫，M7-06 卫生债清理删除。）
    /// 顺序不敏感，但禁止把技能表现表已引用的 `.wav` 重复登记进这里（否则双口径易漂移）。
    /// </summary>
    public static class MorphAudioCatalog
    {
        public static readonly string[] MorphSoundFiles =
        {
            "morph_truebody.wav"
        };

        /// <summary>是否为本白名单声明的变身音效文件（忽略大小写）。</summary>
        public static bool IsMorphSoundFile(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return false;
            for (int i = 0; i < MorphSoundFiles.Length; i++)
            {
                if (string.Equals(fileName, MorphSoundFiles[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}
