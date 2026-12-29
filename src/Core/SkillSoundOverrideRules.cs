using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 2026-12-07 换皮片 2′（规格 §片 2.3 + §8 P0-4 / P0-5）：**显式 skill_id 音效登记簿**（纯核心层）。
    //
    // 为什么需要这份登记簿（而不是直接往 SkillSounds.MapBySkillId 里塞）：
    //   `SkillSounds.Reload()` → `EnsureLoaded()` → `MapBySkillId.Clear()`，控制台一条 `dd_soundreload`
    //   （ConsoleCommands.cs 的 `case "dd_soundreload"`）就会把整张表冲掉重建 —— 如果覆盖只写进表，
    //   reload 之后所有自定义技立刻**静音**（玩家表现为「刚还好好的，敲了个命令就哑了」）。
    //   故覆盖必须有一份**独立于表的登记簿**：EnsureLoaded 灌完 `skill_presentation.csv` 之后统一重放它，
    //   Reload 天然继承（Reload 只是强制重跑 EnsureLoaded）。
    //
    // 本层只存**原始意图**（skill_id + sound_key + 音量 + 音高），不存解析后的可播对象：
    //   · 解析（`prefab/file:/random:/none` 词汇）与钳制区间（volume∈[0,1]、pitch∈[0.1,3]）属宿主
    //     `SkillSounds` 的既有实现（唯一实现点，禁在 Core 写第二份）；Core 里也不该出现 UnityEngine 的 Mathf。
    //   · 表里存的是「解析结果快照」，登记簿存的是「原文」，重放时重新解析 ⇒ 将来解析规则变化自然生效。
    //
    // 🔴 空 sound_key 必须拒收（§8 P0-4，灾难级）：
    //   `SkillSounds.Parse("")` 返回 Kind="none"，而 `IsPlayableSpec` 对 none 判 **true** ⇒ 空串会被注册成
    //   「显式静音」；`Play` 又只在 `spec == null` 时才回落到 fallbackHint（代码默认音效）。结果：所有没填
    //   sound_key 的自定义技从「有默认音效」变成**彻底死寂**。故「空/全空白 = 没填」的判据落在此处唯一一处
    //   （`TrySet` 拒收），宿主 `RegisterSkillIdOverride` 拿到 false 直接 return，不再各写一份。
    // ============================================================================================

    /// <summary>
    /// 一条显式音效登记：<c>skill_id</c> → 原始 <c>sound_key</c> + 音量 + 音高。
    /// <para>值一律是「定义原文」（<c>def.sound_key</c> / <c>def.volume</c> / <c>def.pitch</c>），不做钳制也不做解析。</para>
    /// </summary>
    public sealed class SkillSoundOverrideEntry
    {
        public string SkillId = "";

        /// <summary>原始音效串（<c>sfx_xxx</c> / <c>file:xxx.wav</c> / <c>random:a,b</c> / <c>none</c>）；恒非空。</summary>
        public string SoundRaw = "";

        public float Volume = 1f;
        public float Pitch = 1f;

        public SkillSoundOverrideEntry Clone()
        {
            return new SkillSoundOverrideEntry
            {
                SkillId = SkillId,
                SoundRaw = SoundRaw,
                Volume = Volume,
                Pitch = Pitch,
            };
        }
    }

    /// <summary>
    /// 显式 skill_id 音效登记簿（进程内单例状态；宿主 <c>SkillSounds</c> 是唯一消费面）。
    /// <para>
    /// 键比较用 <see cref="StringComparer.OrdinalIgnoreCase"/>：与宿主表 <c>SkillSounds.MapBySkillId</c> 同口径，
    /// 否则「先登记 <c>DD_Custom_X</c> 再清 <c>dd_custom_x</c>」会清不掉、重放时又按不同键并存两条。
    /// </para>
    /// </summary>
    public static class SkillSoundOverrideRules
    {
        private static readonly Dictionary<string, SkillSoundOverrideEntry> s_entries =
            new Dictionary<string, SkillSoundOverrideEntry>(StringComparer.OrdinalIgnoreCase);

        /// <summary>当前登记条数（宿主日志与测试用）。</summary>
        public static int Count { get { return s_entries.Count; } }

        /// <summary>
        /// 登记（或覆盖）一条显式音效。
        /// <para>
        /// <b>空/空白 <paramref name="soundRaw"/> 一律拒收并返回 false</b>（§8 P0-4：空串会被解析成「显式静音」，
        /// 把所有没填音效的自定义技从默认音效打成死寂）——这是「没填 ≠ 显式静音」判据的唯一实现点。
        /// </para>
        /// <para>
        /// <b>同 id 再登记 = 覆盖</b>（不是追加）：定义库每轮全量重载，玩家改音效后再保存就是覆盖语义；
        /// 也正因如此，宿主每轮注册前会 <see cref="Clear"/> 一次旧登记，防已删/改名的 id 残留（§8 P0-5）。
        /// </para>
        /// </summary>
        /// <returns>true = 已进登记簿（宿主可立即写入活跃表）；false = 拒收（空 id / 空音效）。</returns>
        public static bool TrySet(string skillId, string soundRaw, float volume, float pitch)
        {
            if (string.IsNullOrWhiteSpace(skillId)) return false;
            // P0-4 空串守卫：IsNullOrWhiteSpace 而非 IsNullOrEmpty —— 只有空格/制表符的 sound_key 同样是「没填」，
            // 而 Parse("   ") 会 trim 成空串再落 Kind="none"，与空串同罪。
            if (string.IsNullOrWhiteSpace(soundRaw)) return false;

            string key = skillId.Trim();
            s_entries[key] = new SkillSoundOverrideEntry
            {
                SkillId = key,
                SoundRaw = soundRaw.Trim(),
                Volume = volume,
                Pitch = pitch,
            };
            return true;
        }

        /// <summary>撤销一条登记（未登记不报错）。宿主按 id 摘除活跃表项时用。</summary>
        public static bool Remove(string skillId)
        {
            if (string.IsNullOrWhiteSpace(skillId)) return false;
            return s_entries.Remove(skillId.Trim());
        }

        /// <summary>清空登记簿（宿主每轮定义库重载前调用，防已删 id 残留）。</summary>
        public static void Clear()
        {
            s_entries.Clear();
        }

        /// <summary>
        /// 取当前登记快照（**副本**，键序 = 插入序）。
        /// <para>
        /// 给宿主重放用：重放过程中不得因为 <see cref="Clear"/> / <see cref="TrySet"/> 改动集合而抛
        /// 「集合已修改」——Unity 主线程单线程也照这条写，省得将来挪到别的线程出奇迹故障。
        /// </para>
        /// </summary>
        public static List<SkillSoundOverrideEntry> Snapshot()
        {
            var list = new List<SkillSoundOverrideEntry>(s_entries.Count);
            foreach (KeyValuePair<string, SkillSoundOverrideEntry> kv in s_entries)
            {
                if (kv.Value == null) continue;
                list.Add(kv.Value.Clone());
            }
            return list;
        }

        /// <summary>是否已登记该 id（大小写不敏感；宿主测试/诊断用）。</summary>
        public static bool Contains(string skillId)
        {
            if (string.IsNullOrWhiteSpace(skillId)) return false;
            return s_entries.ContainsKey(skillId.Trim());
        }
    }
}
