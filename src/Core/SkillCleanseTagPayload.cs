using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    /// <summary>
    /// `cleanse` 标签过滤的线上载荷编解码（M8-13b1 · D2 缺口修复）。
    ///
    /// 缺口：远端净化 RPC `DdCleanseAllyEx` 只带 scope+count，**没有 tagFilter**，收到后按 scope 全清 →
    /// 会把玩家无关的原版 Poison / Burning / Frost / Tared 一起清掉（比静默失效更伤体验）。
    /// 本类只做「一段文本装下 scope + count + 标签串」的纯编解码，供新的按标签精确清 RPC 复用；
    /// 标签的归一化 / 分隔符 / 通配词一律走 <see cref="CleanseTagRules"/>（单源，不另写第二套标签语法）。
    ///
    /// 线上形状（单字符串，不拆多字段，便于随包版本演进）：
    /// <c>ddcleanse1\t&lt;scope&gt;\t&lt;count&gt;\t&lt;tag+tag+…&gt;</c>
    /// 首段是载荷版本（与 RPC 名分开演进：换名字=换包，换版本=同名字内演进）。
    /// </summary>
    public static class SkillCleanseTagPayload
    {
        /// <summary>载荷版本头（= <c>SkillCleanseScope</c>/<c>count</c>/标签串三段布局的版本号）。</summary>
        public const string Header = "ddcleanse1";

        private const char FieldSeparator = '\t';

        public static string Serialize(int scopeRaw, int count, IReadOnlyList<string> tags)
        {
            var sb = new StringBuilder(64);
            sb.Append(Header).Append(FieldSeparator)
              .Append(scopeRaw.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator)
              .Append(count.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator);
            if (tags != null)
            {
                bool first = true;
                for (int i = 0; i < tags.Count; i++)
                {
                    string tag = CleanseTagRules.Normalize(tags[i]);
                    if (tag.Length == 0) continue;
                    if (!first) sb.Append(CleanseTagRules.Separator);
                    first = false;
                    sb.Append(tag);
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// 解析：版本头不认 / 段数不对 / 数字不合法 / **scope 越界** / 无标签 → false + 中文 error
        /// （调用方**丢弃整包**且不落地，绝不退化成「按 scope 全清」——那正是本单要修的过度驱散）。
        /// </summary>
        public static bool TryParse(string text, out int scopeRaw, out int count, out List<string> tags, out string error)
        {
            scopeRaw = 0;
            count = 0;
            tags = new List<string>();
            error = null;
            if (string.IsNullOrEmpty(text))
            {
                error = "净化载荷为空";
                return false;
            }

            string[] parts = text.Split(FieldSeparator);
            if (parts.Length != 4)
            {
                error = "净化载荷段数不合法（期望 4 段，实收 " + parts.Length.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }
            if (!string.Equals(parts[0], Header, StringComparison.Ordinal))
            {
                error = "净化载荷版本不识别：" + parts[0];
                return false;
            }
            if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out scopeRaw))
            {
                error = "净化载荷 scope 不合法：" + parts[1];
                return false;
            }
            // 13b2（闸门 #1）：**枚举校验进载荷**。13b1 把越界 scope 回落到 SkillCleanseScope.All（最宽面：
            // 连原版异常一起清），越界输入反而拿到最大权限——与 §5.2「按标签精确清、不多清无关 buff」的契约相反。
            // 现在越界一律整包丢弃（不是回落），两名 RPC 共用同一个解析（见 SkillCleanseScopeWire）。
            SkillCleanseScope parsedScope;
            if (!SkillCleanseScopeWire.TryResolve(scopeRaw, out parsedScope))
            {
                error = "净化载荷 scope 越界：" + parts[1];
                return false;
            }
            if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out count))
            {
                error = "净化载荷 count 不合法：" + parts[2];
                return false;
            }
            tags = CleanseTagRules.Parse(parts[3]);
            if (tags.Count == 0)
            {
                // 空标签集 = 没有要清的东西：按「无操作」处理，退回 scope 全清就违背修复本意
                error = "净化载荷无标签（拒绝退回按 scope 全清）";
                return false;
            }
            return true;
        }
    }

    /// <summary>
    /// scope 数字 → <see cref="SkillCleanseScope"/> 的**唯一**解析口（M8-13b2 闸门 #3）。
    /// 背景：13b1 在两条净化 RPC 里各写了一份
    /// <c>Enum.IsDefined(...) ? (SkillCleanseScope)raw : SkillCleanseScope.All</c>——
    /// 同一语义写两遍就是下一轮漂移的起点，且「越界→全清」本身就是错的（越界输入拿到最大权限）。
    /// 现在：越界一律返回 false，由调用方**整包丢弃**（载荷解析 / 老 RPC 都走这里）。
    /// </summary>
    public static class SkillCleanseScopeWire
    {
        public static bool TryResolve(int raw, out SkillCleanseScope scope)
        {
            scope = SkillCleanseScope.All;
            // 用 Enum.IsDefined 而非区间比较：将来枚举加值/重排也不会静默把越界值当合法值
            if (!Enum.IsDefined(typeof(SkillCleanseScope), raw)) return false;
            scope = (SkillCleanseScope)raw;
            return true;
        }

        /// <summary>把枚举写法固定成整数值（枚举改名/重排不会静默改变线上语义）。</summary>
        public static int ToRaw(SkillCleanseScope scope)
        {
            return (int)scope;
        }
    }
}
