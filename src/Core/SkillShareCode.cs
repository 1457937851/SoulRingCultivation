using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-15a 分享码编解码（纯核心层，netstandard2.1 零新依赖；System.IO.Compression 内置）。
    //
    // 编码：04 规范化 JSON（SkillDefV3Json.Serialize）→ DeflateStream → 信封 → Base64。
    // 信封布局（Base64 之前，按序）：
    //   Magic(3) "DSC" | Version(1) | JsonLen(4 大端) | Deflate(JSON UTF-8) | SHA256(压缩载荷)(32)
    // 校验和 = SHA256(压缩后载荷)：先校验、后解压——校验和吻合保证载荷字节未变；但恶意构造可
    // 自算校验和 + 垃圾 deflate 载荷，DeflateStream.Read 仍会抛 InvalidDataException ⇒ 本类
    // 零 try/catch（Gate b 零空/静默 catch 门禁，与 Core 层 FoodQuickbarCodec/SkillForgeLibraryFile
    // 同口径：异常向上抛由插件层 catch+Log 兜底，分享码导入的 Decode 异常在面板点击路径转人话）。
    //
    // 敏感面（spec 15 范围 2）：信封零玩家身份/世界信息（version + 长度 + 校验和三个元数据字段，
    // 无 ID/名字/世界种子/时间戳）；载荷 = 技能定义规范化 JSON。author 是技能内容字段
    // （默认空串、玩家自行填写，编辑器从不自动写入身份），不额外剥离。
    //
    // 版本口径：信封 Version 是分享码格式版本（当前 1，损坏/未来/未知版本拒绝）；def_version 是
    // 技能内容字段（JSON 内），与「保存到库」同走 04 lint 管线，本类不另立口径。
    // 拒绝口径（C27 同款：不静默钳进、不静默拒绝）：损坏/超长/版本不符/未来版本全部拒绝，
    // 以精确 ErrorKey 报出（UI 层经 L.T/L.F 落人话，Core 零本地化依赖）。
    // ============================================================================================

    public readonly struct ShareCodeEncodeResult
    {
        public readonly bool Ok;
        public readonly string Code;
        public readonly string ErrorKey;

        /// <summary>格式化键（L.F）的参数；无参键恒为空串。</summary>
        public readonly string Detail;

        public ShareCodeEncodeResult(bool ok, string code, string errorKey, string detail)
        {
            Ok = ok;
            Code = code;
            ErrorKey = errorKey ?? "";
            Detail = detail ?? "";
        }

        public static ShareCodeEncodeResult Success(string code)
        {
            return new ShareCodeEncodeResult(true, code, "", "");
        }

        public static ShareCodeEncodeResult Failure(string errorKey, string detail = "")
        {
            return new ShareCodeEncodeResult(false, null, errorKey, detail);
        }
    }

    public readonly struct ShareCodeDecodeResult
    {
        public readonly bool Ok;
        public readonly SkillDefV3 Def;
        public readonly string ErrorKey;

        /// <summary>格式化键（L.F）的参数；无参键恒为空串。</summary>
        public readonly string Detail;

        public ShareCodeDecodeResult(bool ok, SkillDefV3 def, string errorKey, string detail)
        {
            Ok = ok;
            Def = def;
            ErrorKey = errorKey ?? "";
            Detail = detail ?? "";
        }

        public static ShareCodeDecodeResult Success(SkillDefV3 def)
        {
            return new ShareCodeDecodeResult(true, def, "", "");
        }

        public static ShareCodeDecodeResult Failure(string errorKey, string detail = "")
        {
            return new ShareCodeDecodeResult(false, null, errorKey, detail);
        }
    }

    public static class SkillShareCode
    {
        /// <summary>分享码信封格式版本（当前 1；≠ def_version——那是技能内容字段）。</summary>
        public const int CurrentCodeVersion = 1;

        /// <summary>
        /// 编码前规范化 JSON 字节上限：与 14 单「单定义 ≤16KB」同语义，单源派生自
        /// SkillRegistryLimits.MaxDefinitionBytes（15a 二轮 R2：禁独立字面量，漂移由相等锁判红）。
        /// </summary>
        public const int MaxCanonicalJsonBytes = SkillRegistryLimits.MaxDefinitionBytes;

        /// <summary>
        /// 解压后 JSON 字节上限（膨胀炸弹防护）：解压产物即规范化 JSON，与编码侧同一字节预算，
        /// 单源派生自 SkillRegistryLimits.MaxDefinitionBytes（15a 二轮 R2：禁独立字面量）。
        /// </summary>
        public const int MaxInflatedBytes = SkillRegistryLimits.MaxDefinitionBytes;

        /// <summary>
        /// Deflate 最坏膨胀开销（字节）：完全不可压缩数据走 stored 块，每 65535 字节加 5 字节块头
        /// （BFINAL/BTYPE 1 + LEN/NLEN 4），另留 5 字节空收尾块余量（15a 二轮 R2 推导用）。
        /// </summary>
        private const int DeflateWorstCaseOverheadBytes = 5 * (1 + SkillRegistryLimits.MaxDefinitionBytes / 65535) + 5;

        /// <summary>
        /// 分享码字符串字符上限（Base64 后；超长输入直接拒绝）。推导式（15a 二轮 R2，禁「同值」独立字面量）：
        ///   包字节 = HeaderBytes(8) + Deflate(JSON ≤ MaxDefinitionBytes) + ChecksumBytes(32)；
        ///   最坏包字节 = MaxDefinitionBytes + DeflateWorstCaseOverheadBytes + HeaderBytes + ChecksumBytes；
        ///   Base64 字符 = 4 × ceil(包字节 / 3)（整数上取整 = (n + 2) / 3）。
        /// 故字符上限必然大于字节预算（4/3 膨胀）——「同值」口径会误杀合法近上限分享码；
        /// Encode 末道字符闸由此成为数学上不可达的防御兜底。
        /// </summary>
        public const int MaxEncodedChars = 4 * ((SkillRegistryLimits.MaxDefinitionBytes + DeflateWorstCaseOverheadBytes + HeaderBytes + ChecksumBytes + 2) / 3);

        private static readonly byte[] Magic = { (byte)'D', (byte)'S', (byte)'C' };
        private const int HeaderBytes = 3 + 1 + 4;
        private const int ChecksumBytes = 32;
        private const int MinPacketBytes = HeaderBytes + ChecksumBytes + 1;

        // 错误键（UI 层 L.T/L.F 落文案；带参键恒以 Detail 携带参数）
        public const string KeyExportNone = "forge_share_export_none";
        public const string KeyExportInvalid = "forge_share_export_invalid";
        public const string KeyTooLong = "forge_share_too_long";
        public const string KeyEmpty = "forge_share_empty";
        public const string KeyCorrupt = "forge_share_corrupt";
        public const string KeyChecksum = "forge_share_checksum";
        public const string KeyVersionFuture = "forge_share_version_future";
        public const string KeyVersionUnknown = "forge_share_version_unknown";
        public const string KeyBadJson = "forge_share_json";

        /// <summary>
        /// 编码：null 定义 / 超长 → 业务失败（结果对象）；定义含 NaN/Infinity/非法枚举 → 与
        /// SkillDefV3Json.Serialize 同契约上抛 ArgumentException（本类零 catch，插件层 catch+Log）。
        /// </summary>
        public static ShareCodeEncodeResult Encode(SkillDefV3 def)
        {
            if (def == null) return ShareCodeEncodeResult.Failure(KeyExportNone);
            string json = SkillDefV3Json.Serialize(def);
            byte[] jsonBytes = new UTF8Encoding(false).GetBytes(json);
            if (jsonBytes.Length > MaxCanonicalJsonBytes)
            {
                return ShareCodeEncodeResult.Failure(KeyTooLong, Inv(MaxCanonicalJsonBytes));
            }

            byte[] deflated;
            using (var ms = new MemoryStream())
            {
                using (var ds = new DeflateStream(ms, CompressionLevel.Optimal, true))
                {
                    ds.Write(jsonBytes, 0, jsonBytes.Length);
                }
                deflated = ms.ToArray();
            }

            byte[] digest = Sha256(deflated);
            var packet = new byte[HeaderBytes + deflated.Length + ChecksumBytes];
            packet[0] = Magic[0];
            packet[1] = Magic[1];
            packet[2] = Magic[2];
            packet[3] = (byte)CurrentCodeVersion;
            packet[4] = (byte)(jsonBytes.Length >> 24);
            packet[5] = (byte)(jsonBytes.Length >> 16);
            packet[6] = (byte)(jsonBytes.Length >> 8);
            packet[7] = (byte)jsonBytes.Length;
            Array.Copy(deflated, 0, packet, HeaderBytes, deflated.Length);
            Array.Copy(digest, 0, packet, HeaderBytes + deflated.Length, ChecksumBytes);

            string code = Convert.ToBase64String(packet);
            // 字符闸兜底：MaxEncodedChars 已按最坏包字节 4/3 膨胀推导（见常量注释），
            // JSON 字节闸放行后数学上不会触顶；保留作防御（上限常量若漂移此处仍拦）。
            if (code.Length > MaxEncodedChars)
            {
                return ShareCodeEncodeResult.Failure(KeyTooLong, Inv(MaxEncodedChars));
            }
            return ShareCodeEncodeResult.Success(code);
        }

        /// <summary>
        /// 解码：空/损坏/超长/版本不符/未来版本/校验失败/JSON 非法全部拒绝（精确 ErrorKey）。
        /// 恶意/损坏构造（自算校验和 + 垃圾 deflate 载荷）会让解压抛 InvalidDataException——
        /// 本类零 catch，异常上抛由面板点击路径 catch 转人话（forge_share_corrupt）。
        /// </summary>
        public static ShareCodeDecodeResult Decode(string code)
        {
            if (string.IsNullOrEmpty(code)) return ShareCodeDecodeResult.Failure(KeyEmpty);
            string trimmed = code.Trim();
            if (trimmed.Length == 0) return ShareCodeDecodeResult.Failure(KeyEmpty);
            if (trimmed.Length > MaxEncodedChars)
            {
                return ShareCodeDecodeResult.Failure(KeyTooLong, Inv(MaxEncodedChars));
            }

            byte[] packet;
            if (!TryFromBase64(trimmed, out packet)) return ShareCodeDecodeResult.Failure(KeyCorrupt);
            if (packet.Length < MinPacketBytes) return ShareCodeDecodeResult.Failure(KeyCorrupt);
            if (packet[0] != Magic[0] || packet[1] != Magic[1] || packet[2] != Magic[2])
            {
                return ShareCodeDecodeResult.Failure(KeyCorrupt);
            }

            // 版本检查放在解压前：信封级信息，早查早诊（未来版本不用先解 16KB 再拒）。
            int version = packet[3];
            if (version > CurrentCodeVersion)
            {
                return ShareCodeDecodeResult.Failure(KeyVersionFuture, Inv(version));
            }
            if (version < 1)
            {
                return ShareCodeDecodeResult.Failure(KeyVersionUnknown);
            }

            int jsonLen = (packet[4] << 24) | (packet[5] << 16) | (packet[6] << 8) | packet[7];
            if (jsonLen <= 0) return ShareCodeDecodeResult.Failure(KeyCorrupt);
            if (jsonLen > MaxInflatedBytes)
            {
                return ShareCodeDecodeResult.Failure(KeyTooLong, Inv(MaxInflatedBytes));
            }

            int payloadLen = packet.Length - HeaderBytes - ChecksumBytes;
            if (payloadLen <= 0) return ShareCodeDecodeResult.Failure(KeyCorrupt);

            // 校验和 = SHA256(压缩后载荷)：先校验后解压（见文件头注释）。
            byte[] digest = Sha256Slice(packet, HeaderBytes, payloadLen);
            int checksumOffset = packet.Length - ChecksumBytes;
            for (int i = 0; i < ChecksumBytes; i++)
            {
                if (digest[i] != packet[checksumOffset + i])
                {
                    return ShareCodeDecodeResult.Failure(KeyChecksum);
                }
            }

            byte[] jsonBytes;
            if (!TryInflate(packet, HeaderBytes, payloadLen, out jsonBytes))
            {
                return ShareCodeDecodeResult.Failure(KeyTooLong, Inv(MaxInflatedBytes));
            }
            if (jsonBytes.Length != jsonLen) return ShareCodeDecodeResult.Failure(KeyCorrupt);

            string json = new UTF8Encoding(false).GetString(jsonBytes);
            SkillDefV3 def;
            string error;
            if (!SkillDefV3Json.TryDeserialize(json, out def, out error))
            {
                return ShareCodeDecodeResult.Failure(KeyBadJson);
            }
            return ShareCodeDecodeResult.Success(def);
        }

        // ---------- 无异常助手（Gate b 零空/静默 catch 门禁：Core 不 catch） ----------

        private static byte[] Sha256(byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                return sha.ComputeHash(bytes);
            }
        }

        private static byte[] Sha256Slice(byte[] bytes, int offset, int count)
        {
            using (var sha = SHA256.Create())
            {
                return sha.ComputeHash(bytes, offset, count);
            }
        }

        private static string Inv(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Convert.TryFromBase64String（Span 版，不抛）；失败返回 false。</summary>
        private static bool TryFromBase64(string s, out byte[] bytes)
        {
            var buffer = new byte[s.Length];
            int written;
            if (!Convert.TryFromBase64String(s, buffer, out written))
            {
                bytes = null;
                return false;
            }
            var result = new byte[written];
            Array.Copy(buffer, result, written);
            bytes = result;
            return true;
        }

        /// <summary>受控解压：输出超 MaxInflatedBytes 直接失败（不抛、不放任膨胀）。</summary>
        private static bool TryInflate(byte[] packet, int offset, int count, out byte[] result)
        {
            result = null;
            using (var inMs = new MemoryStream(packet, offset, count, false))
            using (var ds = new DeflateStream(inMs, CompressionMode.Decompress))
            using (var outMs = new MemoryStream())
            {
                var buf = new byte[4096];
                int read;
                long total = 0;
                while ((read = ds.Read(buf, 0, buf.Length)) > 0)
                {
                    total += read;
                    if (total > MaxInflatedBytes) return false;
                    outMs.Write(buf, 0, read);
                }
                result = outMs.ToArray();
                return true;
            }
        }
    }
}
