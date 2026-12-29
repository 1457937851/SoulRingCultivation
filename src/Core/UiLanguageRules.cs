using System;

namespace DouluoDalu
{
    // T-lang 界面语言纯规则（尘拍板：新增 cfg [界面]语言 = auto / zh / en，BindLocal 每人自选，auto 跟随 Valheim 游戏语言）。
    //
    // 为什么需要这一层：
    //   全仓双语文本的唯一开关是 L.UseEnglish（Localization.cs 里 zh/en 成对键表 + 三元表达式取列）。在此之前
    //   它在 DouluoDalu.cs 的 BindConfig 里被**硬编码 false**（`L.UseEnglish = false;`），于是英文文本永远不可达：
    //   英文游戏、把游戏语言切成英文、想让朋友用英文玩——统统看不到英文字。本规则把「cfg 三态 + 游戏语言设置」
    //   解析成一个 bool，宿主只负责取输入、写回 L.UseEnglish。
    //
    // 三态语义（拍板口径）：
    //   auto（缺省）= 跟随 Valheim 游戏语言：英文系 → 英文（UseEnglish = true），其余一律中文；
    //   zh          = 强制中文（UseEnglish = false）；
    //   en          = 强制英文（UseEnglish = true）。
    //   **越界值收敛 auto**（手改 cfg 写错值不允许把界面搞成不可读，也不允许静默变中文——auto 在中文端与旧行为等价）。
    //
    // 与 SoulRingVisualStyleRules 同一套值枚举范式：cfg 存字符串 token + 纯函数兜底解析（AcceptableValueList 只约束
    // F1 下拉侧写入，手改 cfg 仍可能写进任意串）。区别是本键**没有**中文候选词——尘拍板值就是 auto/zh/en 三个 ASCII token，
    // 玩家不用手打中文，也不做别名宽容（写错即收敛 auto，语义清晰可测）。
    //
    // 判英文的边界：GetSelectedLanguage() 返回的是语言名（"English" / "Chinese" / "Swedish" …），
    // 而 BCP47 码（"en-US" / "zh-CN"）也可能被别处喂进来，两种写法都认；只认 en/eng/english 三个归一化 token，
    // 不做前缀匹配（否则 "England" 之类会被误判成英文）。
    public static class UiLanguageRules
    {
        // cfg 三态 token（小写 ASCII，大小写与首尾空白宽容）
        public const string ModeAuto = "auto";
        public const string ModeChinese = "zh";
        public const string ModeEnglish = "en";

        // 缺省 = auto（跟随游戏语言；中文游戏下与旧硬编码 false 完全等价）
        public const string DefaultMode = ModeAuto;

        // 全部合法值（宿主拿去挂 AcceptableValueList，F1 渲染成下拉；顺序 = 下拉顺序，缺省项在前）
        public static readonly string[] Tokens = { ModeAuto, ModeChinese, ModeEnglish };

        // BCP47 地区分隔符（静态复用：本判定被宿主按秒复查，不能每次调用 new 一个数组）
        private static readonly char[] s_regionSeparators = { '-', '_' };

        // 值 → 规范 token。空/null/未知/越界一律收敛 auto（绝不返回 null）。
        // 只做 trim + 小写比较：不做同义词宽容，写错就是写错，收敛方向固定 auto。
        public static string Normalize(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return DefaultMode;
            string v = raw.Trim();
            if (v.Length == 0) return DefaultMode;
            if (string.Equals(v, ModeChinese, StringComparison.OrdinalIgnoreCase)) return ModeChinese;
            if (string.Equals(v, ModeEnglish, StringComparison.OrdinalIgnoreCase)) return ModeEnglish;
            if (string.Equals(v, ModeAuto, StringComparison.OrdinalIgnoreCase)) return ModeAuto;
            return DefaultMode;
        }

        // 游戏语言串 → 是否英文系。null/空/未知一律 false（→ 中文），中文是本 Mod 的出厂语言。
        // 认 "English"（GetSelectedLanguage 的实际返回值）与 BCP47 的 en / en-US / en_US（先按 - 和 _ 切掉地区段）。
        public static bool IsEnglishLike(string gameLanguage)
        {
            if (string.IsNullOrEmpty(gameLanguage)) return false;
            string v = gameLanguage.Trim();
            if (v.Length == 0) return false;
            int cut = v.IndexOfAny(s_regionSeparators);
            if (cut > 0) v = v.Substring(0, cut);
            return string.Equals(v, "en", StringComparison.OrdinalIgnoreCase)
                || string.Equals(v, "eng", StringComparison.OrdinalIgnoreCase)
                || string.Equals(v, "english", StringComparison.OrdinalIgnoreCase);
        }

        // 唯一判定入口：cfg 三态 + 游戏语言 → L.UseEnglish。
        // mode 先过 Normalize（越界收敛 auto）；zh/en 强制档**忽略**游戏语言（调用方不必为强制档去读游戏设置）。
        public static bool ResolveUseEnglish(string mode, string gameLanguage)
        {
            string normalized = Normalize(mode);
            if (normalized == ModeEnglish) return true;
            if (normalized == ModeChinese) return false;
            return IsEnglishLike(gameLanguage);
        }
    }
}
