using System;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    /// <summary>
    /// 他人传送请求 / 投递的线上载荷（M8-13c G3 · 工单 13 范围 5「他人传送所有者执行 RPC」）。
    ///
    /// 通路（设计提案 §4.1）：施法者客户端 →（上行 Request）服务器校验 →（下行 Deliver）目标 owner 客户端 → 本地执行。
    /// 上行与下行共用同一个 codec：下行包把服务器收到的 <c>from</c> 原样带回，只供目标端排障日志，
    /// 目标端执行**只用** <c>to</c> 与目标两段 ZDOID。
    ///
    /// 线上形状（与 13b1 <see cref="SkillCleanseTagPayload"/> / 13b2 <see cref="SkillCastVisualPayload"/> 同风格，
    /// 单字符串多段，便于同名字内演进）：
    /// <c>ddtport1\t&lt;skill_id&gt;\t&lt;mode&gt;\t&lt;fx&gt;\t&lt;fy&gt;\t&lt;fz&gt;\t&lt;tx&gt;\t&lt;ty&gt;\t&lt;tz&gt;\t&lt;target_user&gt;\t&lt;target_id&gt;</c>
    /// <list type="bullet">
    /// <item><c>skill_id</c>：走 <see cref="SkillCastVisualPayload.NormalizeSkillId"/>（同一归一化口，不写第二份）。</item>
    /// <item><c>mode</c>：<see cref="SkillDisplacementRules.ToWire(SkillDestinationMode)"/> 的四态线名。服务器侧**不做判定**，
    ///   只用于拒绝日志与 14 单审计；仍然带上（排障要能看出是哪种目的地语义）。</item>
    /// <item><c>fx/fy/fz</c>（from，施法者自报位置）：**只入日志/审计与下行 Deliver 回传，服务器判定一律不用它**
    ///   （flash 闸门 P2-1：距离与跨域用服务器视角的施法者位置，自报 from 填成 dest 就能绕过两道判定）。</item>
    /// <item>6 个 float：InvariantCulture <c>"R"</c>；解析拒 <c>NaN/±Infinity</c>（与 <see cref="TraversalRules.ResolveMaxDistance"/>
    ///   同族守卫）。</item>
    /// <item><c>target_user/target_id</c>：目标 <see cref="ZDOID"/> 两段（long）。不用 peerId 定位目标：
    ///   peerId 会因重连/换机变化，ZDOID 才是实体身份。</item>
    /// </list>
    /// <para>载荷**刻意不带**：<c>count</c>（玩法钳制归 14 单）、<c>casterPeer</c>（服务器从 <c>sender</c> 推，不信自称）、
    /// <c>explored</c>（探索是施法者客户端本地数据，服务器验不了——带一个不验的字段 = 制造「看起来校验了」的假象）、
    /// 上限值（13b2 同款裁决：不信任客户端上报的上限）。</para>
    /// </summary>
    public static class SkillTeleportTargetsPayload
    {
        /// <summary>载荷版本头（= 十一段布局的版本号）。</summary>
        public const string Header = "ddtport1";

        private const char FieldSeparator = '\t';

        /// <summary>mode 线名长度上限（只入日志，防撑爆单包）。</summary>
        private const int MaxModeLength = 32;

        public static string Serialize(
            string skillId, string mode,
            float fromX, float fromY, float fromZ,
            float toX, float toY, float toZ,
            long targetUser, long targetId)
        {
            var sb = new StringBuilder(96);
            sb.Append(Header).Append(FieldSeparator)
              .Append(SkillCastVisualPayload.NormalizeSkillId(skillId)).Append(FieldSeparator)
              .Append(NormalizeMode(mode)).Append(FieldSeparator)
              .Append(fromX.ToString("R", CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(fromY.ToString("R", CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(fromZ.ToString("R", CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(toX.ToString("R", CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(toY.ToString("R", CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(toZ.ToString("R", CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(targetUser.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(targetId.ToString(CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        /// <summary>mode 只入日志：剥控制字符（制表/换行会破坏段布局）+ 截断，不做值域校验（未来加值不炸旧端）。</summary>
        public static string NormalizeMode(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length && sb.Length < MaxModeLength; i++)
            {
                char c = raw[i];
                if (char.IsControl(c)) continue;
                sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        /// <summary>
        /// 解析：版本头不认 / 段数不对 / 数字不合法 / <c>NaN·±Infinity</c> / skill_id 空 / 目标两段全 0
        /// ⇒ false + 中文 error（调用方**整包丢弃**，绝不退化成「传自己」或「无目标全放行」）。
        /// </summary>
        public static bool TryParse(string text, out SkillTeleportTargetsData data, out string error)
        {
            data = null;
            error = null;
            if (string.IsNullOrEmpty(text))
            {
                error = "传送载荷为空";
                return false;
            }

            string[] parts = text.Split(FieldSeparator);
            if (parts.Length != 11)
            {
                error = "传送载荷段数不合法（期望 11 段，实收 " + parts.Length.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }
            if (!string.Equals(parts[0], Header, StringComparison.Ordinal))
            {
                error = "传送载荷版本不识别：" + parts[0];
                return false;
            }
            string skillId = SkillCastVisualPayload.NormalizeSkillId(parts[1]);
            if (skillId.Length == 0)
            {
                error = "传送载荷 skill_id 为空（拒绝按槽位猜定义）";
                return false;
            }

            float fx, fy, fz, tx, ty, tz;
            if (!TryParseFiniteFloat(parts[3], out fx, out error)) { error = "传送载荷 from.x 不合法：" + (error ?? parts[3]); return false; }
            if (!TryParseFiniteFloat(parts[4], out fy, out error)) { error = "传送载荷 from.y 不合法：" + (error ?? parts[4]); return false; }
            if (!TryParseFiniteFloat(parts[5], out fz, out error)) { error = "传送载荷 from.z 不合法：" + (error ?? parts[5]); return false; }
            if (!TryParseFiniteFloat(parts[6], out tx, out error)) { error = "传送载荷 to.x 不合法：" + (error ?? parts[6]); return false; }
            if (!TryParseFiniteFloat(parts[7], out ty, out error)) { error = "传送载荷 to.y 不合法：" + (error ?? parts[7]); return false; }
            if (!TryParseFiniteFloat(parts[8], out tz, out error)) { error = "传送载荷 to.z 不合法：" + (error ?? parts[8]); return false; }

            long targetUser, targetId;
            if (!long.TryParse(parts[9], NumberStyles.Integer, CultureInfo.InvariantCulture, out targetUser))
            {
                error = "传送载荷 target_user 不合法：" + parts[9];
                return false;
            }
            if (!long.TryParse(parts[10], NumberStyles.Integer, CultureInfo.InvariantCulture, out targetId))
            {
                error = "传送载荷 target_id 不合法：" + parts[10];
                return false;
            }
            // ZDOID.ID 是 uint：负值在宿主构造时必然溢出成病态值，直接在 codec 层拒
            if (targetId < 0L)
            {
                error = "传送载荷 target_id 不能为负：" + parts[10];
                return false;
            }
            if (targetUser == 0L && targetId == 0L)
            {
                error = "传送载荷目标两段全 0（ZDOID.None，无目标）";
                return false;
            }

            data = new SkillTeleportTargetsData(skillId, NormalizeMode(parts[2]), fx, fy, fz, tx, ty, tz, targetUser, targetId);
            return true;
        }

        private static bool TryParseFiniteFloat(string text, out float value, out string error)
        {
            value = 0f;
            error = null;
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            {
                error = "非数字";
                return false;
            }
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                error = "非有限数";
                return false;
            }
            return true;
        }
    }

    /// <summary>他人传送载荷的解析结果（纯数据，宿主层拿去校验 / 执行）。</summary>
    public sealed class SkillTeleportTargetsData
    {
        public readonly string SkillId;
        public readonly string Mode;
        public readonly float FromX;
        public readonly float FromY;
        public readonly float FromZ;
        public readonly float ToX;
        public readonly float ToY;
        public readonly float ToZ;
        public readonly long TargetUser;
        public readonly long TargetId;

        public SkillTeleportTargetsData(
            string skillId, string mode,
            float fromX, float fromY, float fromZ,
            float toX, float toY, float toZ,
            long targetUser, long targetId)
        {
            SkillId = skillId ?? "";
            Mode = mode ?? "";
            FromX = fromX;
            FromY = fromY;
            FromZ = fromZ;
            ToX = toX;
            ToY = toY;
            ToZ = toZ;
            TargetUser = targetUser;
            TargetId = targetId;
        }
    }

    /// <summary>
    /// 服务器拒绝 → 施法者的回执载荷（M8-13c G3 · 设计选择 C1）。
    /// 线上形状：<c>ddtportr1\t&lt;reason_code&gt;\t&lt;detail&gt;</c>
    /// <list type="bullet">
    /// <item><c>reason_code</c>：<see cref="SkillTeleportReasonCode"/> 的整数值；越界 ⇒ 整包丢弃。</item>
    /// <item><c>detail</c>：服务器拼的补充（米数等）；剥控制字符 + 截 128（只入人话提示，防撑爆单包）。</item>
    /// </list>
    /// 人话映射单源在 <see cref="SkillTeleportRules.DescribeReason"/>（Core 纯函数，xUnit 锁定拒绝原因 → 人话）。
    /// </summary>
    public static class SkillTeleportTargetsResultPayload
    {
        /// <summary>载荷版本头。</summary>
        public const string Header = "ddtportr1";

        private const char FieldSeparator = '\t';

        private const int MaxDetailLength = 128;

        public static string Serialize(int reasonCode, string detail)
        {
            var sb = new StringBuilder(64);
            sb.Append(Header).Append(FieldSeparator)
              .Append(reasonCode.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(NormalizeDetail(detail));
            return sb.ToString();
        }

        /// <summary>detail 归一化：剥控制字符 + 截断（只入人话提示，不解析、不回显原始输入）。</summary>
        public static string NormalizeDetail(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length && sb.Length < MaxDetailLength; i++)
            {
                char c = raw[i];
                if (char.IsControl(c)) continue;
                sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        /// <summary>解析：版本头不认 / 段数不对 / reasonCode 越界 ⇒ false + 中文 error（整包丢弃，不弹假人话）。</summary>
        public static bool TryParse(string text, out int reasonCode, out string detail, out string error)
        {
            reasonCode = 0;
            detail = "";
            error = null;
            if (string.IsNullOrEmpty(text))
            {
                error = "传送回执载荷为空";
                return false;
            }

            string[] parts = text.Split(FieldSeparator);
            if (parts.Length != 3)
            {
                error = "传送回执载荷段数不合法（期望 3 段，实收 " + parts.Length.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }
            if (!string.Equals(parts[0], Header, StringComparison.Ordinal))
            {
                error = "传送回执载荷版本不识别：" + parts[0];
                return false;
            }
            if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out reasonCode))
            {
                error = "传送回执 reason_code 不合法：" + parts[1];
                return false;
            }
            if (!Enum.IsDefined(typeof(SkillTeleportReasonCode), reasonCode))
            {
                error = "传送回执 reason_code 越界：" + parts[1];
                return false;
            }
            detail = NormalizeDetail(parts[2]);
            return true;
        }
    }
}
