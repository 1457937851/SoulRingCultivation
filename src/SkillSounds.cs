using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace DouluoDalu
{
    // 技能音效表，唯一数据源：Data/skill_presentation.csv（M2 真源，按 skill_id 1:1，列 sound_key|volume|pitch）。
    // 旧 Data/skill_sounds.csv（wuhunId|skillName 覆盖 + #spawn/#fire 后缀变体）已随工单 12 随旧五表删除。
    // 另外支持显式 skill_id 注册（RegisterSkillIdOverride）。
    // sound 取值：
    //   sfx_xxx            原版 prefab 名
    //   file:xxx.wav       自定义音频（放到 Data/Sounds/xxx.wav，仅支持 PCM WAV）
    //   random:a,b,c       从列表里随机
    //   none               不播放（留空 = 用代码默认音效）
    public class DdSoundSpec
    {
        public string Raw;
        public string Kind;     // prefab / file / random / none
        public string Name;
        public string[] Random;
        public float Volume = 1f;
        public float Pitch = 1f;
    }

    public static class SkillSounds
    {
        public static readonly Dictionary<string, DdSoundSpec> MapBySkillId = new Dictionary<string, DdSoundSpec>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, AudioClip> s_clips = new Dictionary<string, AudioClip>();
        private static readonly Dictionary<string, bool> s_logged = new Dictionary<string, bool>();
        private static bool s_loaded;

        public static void EnsureLoaded()
        {
            if (s_loaded) return;
            s_loaded = true;
            MapBySkillId.Clear();

            // 唯一真源：data/skill_presentation.csv（skill_id → sound_key / volume / pitch）
            int skillIdCount = LoadPresentationCsv();
            // 2026-12-07 换皮片 2′（§片 2.3 + §8 P0-5）：灌完表现表后**统一重放**显式登记簿。
            // 为何必须在表之后：表现表是随包基线（1010 行），登记簿是玩家自定义定义的覆盖（dd_custom_*）；
            // 先表后覆盖才能保证「同 id 时玩家定义优先」，且 Reload()（dd_soundreload）只是强制重跑本函数
            // ⇒ 覆盖天然被继承，不再被一次 console 命令打成静音。
            int overrideCount = ReplaySkillIdOverrides();

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[Sound] loaded " + skillIdCount + " skill_id index(es) from presentation table"
                    + (overrideCount > 0 ? " + " + overrideCount + " skill_id override(s) replayed" : ""));
            }
        }

        /// <summary>
        /// 把登记簿（<see cref="SkillSoundOverrideRules"/>）里的显式音效重放进活跃表。
        /// <para>
        /// 登记簿存的是**原文**（sound_key / volume / pitch），本函数重新 <c>Parse</c> + 钳制 ⇒
        /// 解析规则与钳制区间仍然只在 <see cref="SkillSounds"/> 一处（Core 不碰 UnityEngine.Mathf）。
        /// </para>
        /// <para>空 sound_key 已在登记时被 Core 拒收（§8 P0-4），这里不再码第二道判据（单源）。</para>
        /// </summary>
        private static int ReplaySkillIdOverrides()
        {
            List<SkillSoundOverrideEntry> entries = SkillSoundOverrideRules.Snapshot();
            int n = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry == null || string.IsNullOrEmpty(entry.SkillId)) continue;
                var spec = BuildSpec(entry.SoundRaw, entry.Volume, entry.Pitch);
                if (!IsPlayableSpec(spec)) continue;
                MapBySkillId[entry.SkillId] = spec;
                n++;
            }
            return n;
        }

        /// <summary>
        /// 由原始音效串构造可播 spec（解析 + 钳制）：音量/音高区间**只在这里**定义，
        /// 重放与即时注册两条路都走它（防两处钳制漂移）。
        /// </summary>
        private static DdSoundSpec BuildSpec(string soundRaw, float volume, float pitch)
        {
            var spec = Parse(soundRaw);
            spec.Volume = Mathf.Clamp01(volume);
            spec.Pitch = Mathf.Clamp(pitch, 0.1f, 3f);
            return spec;
        }

        private static bool IsPlayableSpec(DdSoundSpec spec)
        {
            if (spec == null) return false;
            if (spec.Kind == "none" || spec.Kind == "prefab" || spec.Kind == "file") return true;
            return spec.Kind == "random" && spec.Random != null && spec.Random.Length > 0;
        }

        // 从 SkillPresentationRuntime 取已解析的表现行，填 MapBySkillId（含 sound_key / volume / pitch）。
        // 表现表是 M2 真源，解析与解码错误已在 SkillPresentationRuntime 里打过日志，这里不重复兜一层 catch。
        private static int LoadPresentationCsv()
        {
            int n = 0;
            IReadOnlyDictionary<string, SkillPresentationRowV2> rows = SkillPresentationRuntime.Rows;
            foreach (KeyValuePair<string, SkillPresentationRowV2> kv in rows)
            {
                var row = kv.Value;
                if (row == null || string.IsNullOrEmpty(row.SkillId) || string.IsNullOrEmpty(row.SoundKey)) continue;
                string rawKey = row.SoundKey.Trim();
                DdSoundSpec spec;
                if (rawKey.Equals("none", StringComparison.OrdinalIgnoreCase))
                {
                    spec = Parse("none");
                }
                else if (rawKey.StartsWith("random:", StringComparison.OrdinalIgnoreCase)
                         || rawKey.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                         || SkillCsvV2Parser.IsVanillaPrefabSoundKey(rawKey))
                {
                    spec = Parse(rawKey);
                }
                else
                {
                    string normalizedWav = SkillCsvV2Parser.NormalizeSoundKey(rawKey);
                    spec = string.IsNullOrEmpty(normalizedWav) ? Parse("none") : Parse("file:" + normalizedWav);
                }

                spec.Volume = Mathf.Clamp01(row.Volume);
                spec.Pitch = Mathf.Clamp(row.Pitch, 0.1f, 3f);
                if (IsPlayableSpec(spec))
                {
                    MapBySkillId[kv.Key] = spec;
                    n++;
                }
            }
            return n;
        }

        public static void Reload()
        {
            s_loaded = false;
            s_clips.Clear();
            EnsureLoaded();
        }

        public static void RegisterSkillIdOverride(string skillId, string soundRaw, float volume = 1f, float pitch = 1f)
        {
            // §8 P0-4 空串守卫的**唯一实现点**在 Core（SkillSoundOverrideRules.TrySet）：空/全空白 sound_key =
            // 「没填」而不是「显式静音」——Parse("") 会得到 Kind="none" 且 IsPlayableSpec 判 true，一旦注册就
            // 把这条技能从「默认音效」变成「彻底死寂」。拒收时什么都不做（表不动、登记簿不动）。
            if (!SkillSoundOverrideRules.TrySet(skillId, soundRaw, volume, pitch)) return;
            EnsureLoaded();
            // 即时生效：本会话内新保存/刚加载的定义不必等下一次 Reload 就能出声（登记簿已记，重放是幂等的）
            string key = skillId.Trim();
            var spec = BuildSpec(soundRaw, volume, pitch);
            if (IsPlayableSpec(spec)) MapBySkillId[key] = spec;
        }

        /// <summary>
        /// 清空显式登记簿，并把已写进活跃表的覆盖项摘掉（2026-12-07 换皮片 2′ · §8 P0-5）。
        /// <para>
        /// 调用点 = 宿主定义库加载点每轮开头（<c>SkillSystem.LoadCustomDefinitions</c>）：定义库是全量重载，
        /// 上一轮存在、这一轮已删/已改名的 id 不得把旧音效赖在表里。
        /// </para>
        /// <para>
        /// 摘完补跑一次 <see cref="LoadPresentationCsv"/>：若某个覆盖 id 恰好也在表现表里有行（内置 id 被自定义
        /// 覆盖的极端情形），直接把覆盖项删掉会让它连基线行都没了；重填一遍即可回到表值。不调 <c>Reload()</c>
        /// 是因为那会顺带清空音乐缓存 <c>s_clips</c>（下次施放要重新读盘，白白顿一下）。
        /// </para>
        /// </summary>
        public static void ClearSkillIdOverrides()
        {
            List<SkillSoundOverrideEntry> entries = SkillSoundOverrideRules.Snapshot();
            SkillSoundOverrideRules.Clear();
            if (entries.Count == 0) return;
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry != null && !string.IsNullOrEmpty(entry.SkillId)) MapBySkillId.Remove(entry.SkillId);
            }
            if (s_loaded) LoadPresentationCsv();
        }

        private static DdSoundSpec Parse(string raw)
        {
            var s = new DdSoundSpec();
            s.Raw = raw == null ? "" : raw.Trim();
            string low = s.Raw.ToLowerInvariant();
            if (s.Raw.Length == 0) { s.Kind = "none"; return s; }
            if (low == "none" || low == "无" || low == "空" || low == "-") { s.Kind = "none"; return s; }
            if (low.StartsWith("random:"))
            {
                s.Kind = "random";
                s.Random = s.Raw.Substring(7).Split(',');
                for (int i = 0; i < s.Random.Length; i++) s.Random[i] = s.Random[i].Trim();
                return s;
            }
            if (low.StartsWith("file:"))
            {
                s.Kind = "file";
                s.Name = s.Raw.Substring(5).Trim();
                return s;
            }
            s.Kind = "prefab";
            s.Name = s.Raw;
            return s;
        }

        private static float ParseFloat(string s, float fallback)
        {
            float v;
            if (float.TryParse((s == null ? "" : s.Trim()), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return fallback;
        }

        /// <summary>
        /// 按 <see cref="OrbitVolleyRules.ResolveSoundKeys"/> 优先级解析音效：
        /// 对 <see cref="SkillIdFormat.PresentationKeyCandidates"/> 的每个候选（直查 → 剥变体后缀）分别生成
        /// `候选id#后缀` → `候选id` 键，全部 `skill_id` 形态键在前；`wuhunId|skillName#后缀` → `wuhunId|skillName` 兜底仍排最后。
        /// 【2026-12-24 器武魂音效修复】v4 内置技能 id 带变体后缀（`W01_A01a`）而表现表主键是 base id（`W01_A01`），
        /// 剥后缀统一走 <see cref="SkillIdFormat.PresentationKeyCandidates"/>（全仓唯一实现点，本处不得自写第二份剪裁）。
        /// </summary>
        public static DdSoundSpec Resolve(string skillId, string wid, string name, string slotSuffix = "")
        {
            EnsureLoaded();
            string effectiveSkillId = skillId ?? "";
            string effectiveName = name ?? "";
            string effectiveSuffix = slotSuffix ?? "";
            if (string.IsNullOrEmpty(effectiveSuffix) && effectiveName.IndexOf('#') >= 0)
            {
                int idx = effectiveName.IndexOf('#');
                effectiveSuffix = effectiveName.Substring(idx + 1).Trim();
                effectiveName = effectiveName.Substring(0, idx).Trim();
            }
            if (!string.IsNullOrEmpty(effectiveSkillId))
            {
                string norm = SkillIdFormat.Normalize(effectiveSkillId);
                if (norm.Length > 0) effectiveSkillId = norm;
            }
            else if (!string.IsNullOrEmpty(wid) && !string.IsNullOrEmpty(effectiveName))
            {
                var pool = SkillSystem.PoolOf(wid);
                if (pool != null)
                {
                    for (int i = 0; i < pool.Count; i++)
                    {
                        var def = pool[i];
                        if (def != null && string.Equals(def.Name, effectiveName, StringComparison.Ordinal))
                        {
                            string norm = SkillIdFormat.Normalize(def.SkillId);
                            effectiveSkillId = norm.Length > 0 ? norm : (def.SkillId ?? "");
                            break;
                        }
                    }
                }
            }

            // 2026-12-24 器武魂音效修复：按候选序（直查 → 剥变体后缀）逐个生成音效键；
            // 候选序单源 = SkillIdFormat.PresentationKeyCandidates（不得在本方法自写去掉末位字符的剪裁）。
            var candidates = new List<string>(8);
            IReadOnlyList<string> idCandidates = SkillIdFormat.PresentationKeyCandidates(effectiveSkillId);
            for (int c = 0; c < idCandidates.Count; c++)
            {
                IReadOnlyList<string> perCandidate = OrbitVolleyRules.ResolveSoundKeys(idCandidates[c], null, null, effectiveSuffix);
                for (int i = 0; i < perCandidate.Count; i++) AddUniqueSoundKey(candidates, perCandidate[i]);
            }
            // `wuhunId|skillName` 旧式兜底仍留最后（全部 skill_id 候选均未命中才用）。
            IReadOnlyList<string> legacyKeys = OrbitVolleyRules.ResolveSoundKeys("", wid, effectiveName, effectiveSuffix);
            for (int i = 0; i < legacyKeys.Count; i++) AddUniqueSoundKey(candidates, legacyKeys[i]);

            for (int i = 0; i < candidates.Count; i++)
            {
                string key = candidates[i];
                DdSoundSpec spec;
                if (MapBySkillId.TryGetValue(key, out spec) && spec != null) return spec;
            }
            return null;
        }

        private static void AddUniqueSoundKey(List<string> keys, string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            for (int i = 0; i < keys.Count; i++)
            {
                if (string.Equals(keys[i], key, StringComparison.Ordinal)) return;
            }
            keys.Add(key);
        }

        public static void Play(SoulState soul, Player player, string skillId, string wid, string name, string slotSuffix, string fallbackHint)
        {
            // M8-28 C04：7 参重载保留兼容，但不再静默丢覆盖层——覆盖层文本从 soul 单源取（SoulSkillFx.OverlayText），
            // 未设覆盖层时 = ""，ResolveWithOverlay 直落基线解析，与旧行为逐字一致。
            Play(soul, player, skillId, wid, name, slotSuffix, fallbackHint, SoulSkillFx.OverlayText(soul));
        }

        /// <summary>带演出覆盖层的播放：覆盖层优先，缺省回落基线解析。</summary>
        public static void Play(SoulState soul, Player player, string skillId, string wid, string name, string slotSuffix, string fallbackHint, string overlayText)
        {
            try
            {
                if (player == null) return;
                var spec = ResolveWithOverlay(skillId, wid, name, slotSuffix, overlayText);
                if (spec == null)
                {
                    if (!string.IsNullOrEmpty(fallbackHint)) PlayPrefab(player, fallbackHint, 1f, 1f);
                    return;
                }
                PlaySpec(player, spec);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Sound] play failed: " + e.Message);
            }
        }

        /// <summary>覆盖层优先的音效解析：覆盖层有 sound 覆盖时直接按其构造 spec（含显式 none 静音），否则回落 Resolve。</summary>
        public static DdSoundSpec ResolveWithOverlay(string skillId, string wid, string name, string slotSuffix, string overlayText)
        {
            if (!string.IsNullOrEmpty(overlayText) && !string.IsNullOrEmpty(skillId))
            {
                PresentationOverlayEntry e;
                if (PresentationOverlay.TryGetEntry(overlayText, skillId, out e) && e != null && e.HasSound && !string.IsNullOrEmpty(e.SoundKey))
                {
                    var spec = Parse(e.SoundKey);
                    spec.Volume = Mathf.Clamp01(e.Volume);
                    spec.Pitch = Mathf.Clamp(e.Pitch, 0.1f, 3f);
                    return spec;
                }
            }
            return Resolve(skillId, wid, name, slotSuffix);
        }

        private static void PlaySpec(Player player, DdSoundSpec spec)
        {
            if (player == null || spec == null) return;
            switch (spec.Kind)
            {
                case "none":
                    return;
                case "prefab":
                    PlayPrefab(player, spec.Name, spec.Volume, spec.Pitch);
                    return;
                case "file":
                    PlayFile(player, spec.Name, spec.Volume, spec.Pitch);
                    return;
                case "random":
                    if (spec.Random != null && spec.Random.Length > 0)
                    {
                        string pick = spec.Random[UnityEngine.Random.Range(0, spec.Random.Length)];
                        if (pick.ToLowerInvariant().StartsWith("file:")) PlayFile(player, pick.Substring(5), spec.Volume, spec.Pitch);
                        else PlayPrefab(player, pick, spec.Volume, spec.Pitch);
                    }
                    return;
            }
        }

        public static bool PlayPrefab(Player player, string prefabName, float volume, float pitch)
        {
            try
            {
                var scene = ZNetScene.instance;
                if (player == null || scene == null || string.IsNullOrEmpty(prefabName)) return false;
                GameObject prefab = null;
                try { prefab = scene.GetPrefab(prefabName); } catch { prefab = null; }
                if (prefab == null && scene.m_prefabs != null)
                {
                    for (int i = 0; i < scene.m_prefabs.Count; i++)
                    {
                        var g = scene.m_prefabs[i];
                        if (g != null && g.name == prefabName) { prefab = g; break; }
                    }
                }
                if (prefab == null) { LogOnce("prefab:" + prefabName, "NOT FOUND"); return false; }
                var go = UnityEngine.Object.Instantiate(prefab, player.transform.position + Vector3.up * 1.2f, Quaternion.identity);
                if (go == null) return false;
                try
                {
                    var aps = go.GetComponentsInChildren<AudioSource>(true);
                    for (int i = 0; i < aps.Length; i++)
                    {
                        aps[i].volume = Mathf.Clamp01(volume);
                        aps[i].pitch = Mathf.Clamp(pitch, 0.1f, 3f);
                    }
                }
                catch { }
                ZNetDestroyUtil.ScheduleDestroy(go, 4f);
                LogOnce("prefab:" + prefabName, prefabName);
                return true;
            }
            catch { return false; }
        }

        public static bool PlayFile(Player player, string fileName, float volume, float pitch)
        {
            try
            {
                if (player == null || string.IsNullOrEmpty(fileName)) return false;
                var clip = LoadClip(fileName);
                if (clip == null) { LogOnce("file:" + fileName, "NOT FOUND"); return false; }
                var go = new GameObject("dd_custom_sfx");
                go.transform.position = player.transform.position + Vector3.up * 1.2f;
                var src = go.AddComponent<AudioSource>();
                src.clip = clip;
                src.volume = Mathf.Clamp01(volume);
                src.pitch = Mathf.Clamp(pitch, 0.1f, 3f);
                src.spatialBlend = 0.6f;
                src.Play();
                UnityEngine.Object.Destroy(go, clip.length / Mathf.Max(0.1f, pitch) + 0.5f);
                LogOnce("file:" + fileName, fileName);
                return true;
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[Sound] file play failed: " + e.Message); return false; }
        }

        public static AudioClip LoadClip(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return null;
            AudioClip clip;
            if (s_clips.TryGetValue(fileName, out clip) && clip != null) return clip;
            try
            {
                string path = DataPaths.SoundFile(fileName);
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Sound] missing audio file: " + (path ?? fileName));
                    return null;
                }
                clip = LoadWav(path);
                if (clip != null) s_clips[fileName] = clip;
                return clip;
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[Sound] wav load failed: " + e.Message); return null; }
        }

        // 最小 WAV 解析：PCM 8/16-bit，单/双声道
        private static AudioClip LoadWav(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            if (data.Length < 44) return null;
            if (data[0] != 'R' || data[1] != 'I' || data[2] != 'F' || data[3] != 'F') return null;
            int pos = 12;
            int channels = 1, sampleRate = 44100, bits = 16, dataOffset = -1, dataLen = 0;
            while (pos + 8 <= data.Length)
            {
                string chunk = "" + (char)data[pos] + (char)data[pos + 1] + (char)data[pos + 2] + (char)data[pos + 3];
                int size = BitConverter.ToInt32(data, pos + 4);
                int body = pos + 8;
                if (chunk == "fmt ")
                {
                    channels = BitConverter.ToInt16(data, body + 2);
                    sampleRate = BitConverter.ToInt32(data, body + 4);
                    bits = BitConverter.ToInt16(data, body + 14);
                }
                else if (chunk == "data")
                {
                    dataOffset = body;
                    dataLen = Math.Min(size, data.Length - body);
                    break;
                }
                pos = body + size + (size % 2);
            }
            if (dataOffset < 0 || bits != 16) { DouluoPlugin.Log.LogWarning("[Sound] only 16-bit PCM wav supported: " + path); return null; }
            int sampleCount = dataLen / 2;
            int frames = sampleCount / Mathf.Max(1, channels);
            var samples = new float[sampleCount];
            for (int i = 0; i < sampleCount; i++) samples[i] = BitConverter.ToInt16(data, dataOffset + i * 2) / 32768f;
            var clip = AudioClip.Create(Path.GetFileNameWithoutExtension(path), frames, Mathf.Max(1, channels), sampleRate, false);
            // 明确走 float[] 重载（老 csc 不支持 ReadOnlySpan 重载，可能编译报错）
            try
            {
                var mi = typeof(AudioClip).GetMethod("SetData", new Type[] { typeof(float[]), typeof(int) });
                if (mi != null) mi.Invoke(clip, new object[] { samples, 0 });
            }
            catch { }
            return clip;
        }

        private static void LogOnce(string key, string result)
        {
            try
            {
                if (s_logged.ContainsKey(key)) return;
                s_logged[key] = true;
                DouluoPlugin.Log.LogInfo("[Sound] " + key + " -> " + result);
            }
            catch { }
        }
    }
}
