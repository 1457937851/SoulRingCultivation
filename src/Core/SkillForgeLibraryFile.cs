using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-05c2 定义库文件安全 IO（纯核心层，零 Unity / BepInEx / Harmony 引用，离线 xUnit 直接断言）。
    // 原子写 = 同目录临时文件写满 → File.Replace（目标已存在，原子替换）/ File.Move（目标不存在）；
    //   崩溃/失败时旧库保留（绝不截断 JSON），杜绝「写入中断 → 解析失败 → 回落空库 → 自定义全丢」。
    // 读 = 损坏文件先备份 .bak 再回落空库（不静默覆盖旧字节，旧数据可人工修复）。
    // 本类不 catch（零空/静默 catch，配合上层 SkillForgeLibraryStore 的 try/catch + LogWarning 兜底）；
    // IO 异常向上抛出由调用方处理，保证棘轮不因本文件新增空 catch 而告警。
    // ============================================================================================

    public static class SkillForgeLibraryFile
    {
        /// <summary>
        /// 原子写文件：临时文件写满后 File.Replace / File.Move 替换。异常向上抛（调用方 catch + 记日志）。
        /// </summary>
        public static void AtomicWrite(string path, string content, Encoding encoding)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentNullException("path");
            if (content == null) throw new ArgumentNullException("content");
            if (encoding == null) throw new ArgumentNullException("encoding");

            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(tmp, content, encoding);
            if (File.Exists(path))
            {
                File.Replace(tmp, path, null); // 原子替换：旧文件保留到替换完成
            }
            else
            {
                File.Move(tmp, path);
            }
        }

        /// <summary>
        /// 读取并解析定义库（兼容旧签名，丢弃拒收明细）。文件不存在 = 成功空库；**逐定义拒收**见五参重载。
        /// </summary>
        public static bool TryLoad(string path, Encoding encoding, out List<SkillDefV3> defs, out string error)
        {
            List<SkillLegacyRejectRules.SkillLegacyRejection> ignored;
            return TryLoad(path, encoding, out defs, out error, out ignored);
        }

        /// <summary>
        /// 读取并解析**用户自定义技能库**（R4b 拒收门唯一接入点）。
        /// <para>三级行为：</para>
        /// <para>① 库级解析成功 ⇒ 逐定义过 <see cref="SkillLegacyRejectRules.TryEvaluate"/>（已删参数键）；
        ///    夹带旧参数的定义进 <paramref name="rejected"/>、其余照常用，**不备份 .bak**（文件没坏）。</para>
        /// <para>② 库级解析失败（典型 = 旧版写的 `delivery:"multi_hit"` / `special_handler:"ally_damage_share"`）
        ///    ⇒ **逐定义抢救**：能把结构读出来的库，只把坏定义挑进 <paramref name="rejected"/>，其余照常用。
        ///    这是本批的核心收益：以前一个旧定义就能让整库回落空库。</para>
        /// <para>③ 结构性损坏（JSON 都读不动 / 版本高于 <see cref="SkillForgeLibraryCodec.CurrentVersion"/>）
        ///    ⇒ 保持旧行为 fail-closed：备份 .bak、返 false、回落空库。</para>
        /// <para>铁律：**codec 本体一行未动**（golden 冻结件直读 codec，加门 = 整库拒收灾难）。
        /// IO 异常向上抛（调用方 catch + 记日志）。成功返 true（defs 非 null）。</para>
        /// </summary>
        public static bool TryLoad(string path, Encoding encoding, out List<SkillDefV3> defs, out string error,
                                   out List<SkillLegacyRejectRules.SkillLegacyRejection> rejected)
        {
            defs = null;
            error = null;
            rejected = new List<SkillLegacyRejectRules.SkillLegacyRejection>();
            if (string.IsNullOrEmpty(path))
            {
                defs = new List<SkillDefV3>();
                return true;
            }
            if (!File.Exists(path))
            {
                defs = new List<SkillDefV3>();
                return true;
            }
            string json = File.ReadAllText(path, encoding);

            List<SkillDefV3> parsed;
            string parseError;
            if (SkillForgeLibraryCodec.TryParse(json, out parsed, out parseError))
            {
                defs = FilterRejected(parsed, rejected);
                return true;
            }

            // 库级解析失败：先试逐定义抢救（只接用户库；结构性损坏/版本过新仍 fail-closed）
            List<SkillDefV3> salvaged;
            string salvageError;
            if (TrySalvageUserLibrary(json, out salvaged, out rejected, out salvageError))
            {
                defs = salvaged;
                return true;
            }

            // 结构性损坏：备份损坏文件，保留旧字节（.bak 可人工修复），回落空库
            error = string.IsNullOrEmpty(salvageError) ? parseError : salvageError;
            File.Copy(path, path + ".bak", true);
            defs = null;
            return false;
        }

        /// <summary>已成功解析的定义逐条过拒收判据（只查已删参数键；枚举值类判据在解析前就断了）。</summary>
        private static List<SkillDefV3> FilterRejected(List<SkillDefV3> parsed,
                                                       List<SkillLegacyRejectRules.SkillLegacyRejection> rejected)
        {
            var kept = new List<SkillDefV3>(parsed == null ? 0 : parsed.Count);
            if (parsed == null) return kept;
            for (int i = 0; i < parsed.Count; i++)
            {
                SkillDefV3 def = parsed[i];
                if (def == null) continue;
                SkillLegacyRejectRules.SkillLegacyRejectKind kind;
                string detail;
                if (SkillLegacyRejectRules.TryEvaluate(def, out kind, out detail))
                {
                    rejected.Add(new SkillLegacyRejectRules.SkillLegacyRejection
                    {
                        SkillId = def.SkillId,
                        Kind = kind,
                        Detail = detail
                    });
                    continue;
                }
                kept.Add(def);
            }
            return kept;
        }

        /// <summary>
        /// 库级解析失败时的**逐定义抢救**（结构规则与 codec 同口径：顶层对象、`version` 不高于当前、
        /// `skills` 为数组、结尾无多余内容；差异只在「单条坏定义不拖死整库」）。
        /// 返回 false = 结构层面就不同读（调用方回落 .bak 语义），true = 抢救完成（可能 0 条可用）。
        /// </summary>
        private static bool TrySalvageUserLibrary(string json, out List<SkillDefV3> defs,
                                                  out List<SkillLegacyRejectRules.SkillLegacyRejection> rejected,
                                                  out string error)
        {
            defs = new List<SkillDefV3>();
            rejected = new List<SkillLegacyRejectRules.SkillLegacyRejection>();
            error = null;

            var r = new MiniJsonReader(json);
            int version = 0;
            r.SkipWs();
            if (!r.Expect('{'))
            {
                error = r.Error;
                return false;
            }

            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}'))
                {
                    r.Advance();
                    break;
                }
                if (!first)
                {
                    if (!r.Expect(','))
                    {
                        error = r.Error;
                        return false;
                    }
                }
                first = false;

                string key;
                if (!r.ReadString(out key))
                {
                    error = r.Error;
                    return false;
                }
                if (!r.Expect(':'))
                {
                    error = r.Error;
                    return false;
                }

                if (string.Equals(key, "version", StringComparison.Ordinal))
                {
                    if (!r.ReadInt(out version))
                    {
                        error = r.Error;
                        return false;
                    }
                }
                else if (string.Equals(key, "skills", StringComparison.Ordinal))
                {
                    if (!ReadSalvagedSkills(r, defs, rejected, out error)) return false;
                }
                else if (!r.SkipValue())
                {
                    error = r.Error;
                    return false;
                }
            }

            r.SkipWs();
            if (r.Pos < r.Length)
            {
                error = "定义库 JSON 结尾有多余内容";
                return false;
            }

            if (version > SkillForgeLibraryCodec.CurrentVersion)
            {
                error = "定义库版本 " + version.ToString(CultureInfo.InvariantCulture)
                        + " 高于当前支持版本 " + SkillForgeLibraryCodec.CurrentVersion.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            return true;
        }

        private static bool ReadSalvagedSkills(MiniJsonReader r, List<SkillDefV3> defs,
                                               List<SkillLegacyRejectRules.SkillLegacyRejection> rejected,
                                               out string error)
        {
            error = null;
            r.SkipWs();
            if (!r.Expect('['))
            {
                error = r.Error;
                return false;
            }

            while (true)
            {
                r.SkipWs();
                if (r.Peek(']'))
                {
                    r.Advance();
                    return true;
                }
                if (defs.Count > 0 || rejected.Count > 0)
                {
                    if (!r.Expect(','))
                    {
                        error = r.Error;
                        return false;
                    }
                }

                string raw;
                if (!r.ReadRawValue(out raw))
                {
                    error = r.Error;
                    return false;
                }

                SkillDefV3 def;
                string defError;
                if (SkillDefV3Json.TryDeserialize(raw, out def, out defError))
                {
                    SkillLegacyRejectRules.SkillLegacyRejectKind kind;
                    string detail;
                    if (SkillLegacyRejectRules.TryEvaluate(def, out kind, out detail))
                    {
                        rejected.Add(new SkillLegacyRejectRules.SkillLegacyRejection
                        {
                            SkillId = def.SkillId,
                            Kind = kind,
                            Detail = detail
                        });
                        continue;
                    }
                    defs.Add(def);
                    continue;
                }

                // 读不出来：定向归因（退役枚举值/已删键），归不出来就用通用解析失败原因
                string skillId;
                SkillLegacyRejectRules.SkillLegacyRejectKind rawKind;
                string rawDetail;
                SkillLegacyRejectRules.TryEvaluateRawDef(raw, out skillId, out rawKind, out rawDetail);
                if (rawKind == SkillLegacyRejectRules.SkillLegacyRejectKind.None)
                {
                    rawKind = SkillLegacyRejectRules.SkillLegacyRejectKind.Unparsable;
                    rawDetail = defError;
                }
                rejected.Add(new SkillLegacyRejectRules.SkillLegacyRejection
                {
                    SkillId = skillId,
                    Kind = rawKind,
                    Detail = rawDetail
                });
            }
        }
    }
}
