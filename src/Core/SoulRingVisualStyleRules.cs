using System;

namespace DouluoDalu
{
    // 魂环「显示风格」纯规则（尘 2026-12-01 拍板：设置里**一个键切换整组组合，悬浮 + 落地 + 掉落盘一起切**）：
    //
    //   新版（缺省）= 完整版面纹魔法阵悬浮族（FaceFull*，精修 5/7）+ 星芒落地族（现 Ground*，精修 4）
    //   经典          = 旧面纹魔法阵悬浮族（Face*，工单 10 终版）+ 旧窄槽雕花落地族（git 7ec8d74 原样复活）
    //   素阵（第 3 轮）= 素雅黑白单带魔法阵悬浮族（FacePlain*）+ 素阵落地族（GroundPlain*）
    //                      参考图：一条灰色半透宽带夹在两条黑锐线之间 + 32 小四芒星 + 8 大结簇 + 内外两圈细字弧
    //                      + 四正位**嵌套双叶刃**（仅悬浮 FacePlain 口径：原地复用 FaceFullLeafBlades，故外叶 + 内叶
    //                      双轮廓、基部带钩瓣）；落地 GroundPlain 不是同一语汇——窄带预算小，那里只把缩放后的
    //                      len/wMax 实参喂给 FaceFullLeafOutline，是**单层中空叶刃**；
    //                      无雾/无齿/无 hairline/无点列/无大锚（素雅）
    //
    // 为什么规则要放在 Core（而不是 Unity 层某个 const）：
    //   ① Unity 层（src/SoulRingVisual.cs）跑不进 xUnit，本仓范式是「值类断言进 Core、调用点断言读源码」；
    //      风格 token 解析/回落 + 旧族桶宽表是本单唯二的「纯值」东西，钉在 CI 里才防得住回归。
    //   ② 这是**每人自选**的本地键（cfg BindLocal），解析必须容错：手改 cfg 写错值绝不能让魂环变没或抛异常。
    //
    // 值枚举范式：沿用本仓既有「wire token + 纯函数解析 + 未知值回落缺省」那套（见 SkillChannelMatrix 的
    // release_mode：on_release/on_complete/either，未知值 → 回落 on_release）。理由：
    //   - 值本身要中文（全中文化），而 ConfigEntry<enum> 在 F1 配置管理器里只会显示英文成员名；
    //   - 宿主给该键挂了 AcceptableValueList（F1 渲染成下拉，玩家不用手打中文），但 AcceptableValueList
    //     只约束 UI 侧写入，手改 cfg 仍可能写进任意串 → 必须有一个纯函数兜底解析。
    //
    // 第 3 轮（2026-12-01）升级：由布尔 IsClassic 升为**三态** ResolveStyle（0 新版 / 1 经典 / 2 素阵），
    // 全仓读风格点统一走它（源码锁计数钉死）；IsClassic / IsPlain 仅是它的派生便利函数，不得各写一套解析。
    //
    // 与 SoulRingGroundBandRules（新版带宽预算真源）的关系：**零依赖**。
    // 旧落地族是另一套规格（窄槽 6.8/4.7/3.2/2.4cm），其桶宽表按工单要求「自带常量表」，逐位抄自 git 7ec8d74，
    // 绝不复用新版 w=0.08800/0.06092/0.04168/0.02850 —— 复用会把新版的 8.8cm 宽带预算套到旧窄槽上（旧族贴图窗只有 ±1 nu，
    // 带宽本身不进贴图，但世界带宽会直接翻 30%，落地观感就不是「经典」了）。
    // 素阵落地族相反：它**复用**新版带宽预算（同为 8.8cm 档），只有图案语汇不同。
    public static class SoulRingVisualStyleRules
    {
        // 三档风格枚举（数值就是 cfg 解析结果：0 新版 / 1 经典 / 2 素阵；新值只准往后追加，禁插入改序）
        public enum Style
        {
            Modern = 0,
            Classic = 1,
            Plain = 2,
        }

        // ---- 风格 token（cfg 值就写这三个中文串）----
        public const string ClassicToken = "经典";
        public const string ModernToken = "新版";
        public const string PlainToken = "素阵";
        // 缺省 = 新版（尘拍板：新装/老档一律先看新版；经典/素阵是给「想换口味」的人手动切的）
        public const string DefaultToken = ModernToken;

        // 全部合法 token（宿主拿去挂 AcceptableValueList，测试拿它做穷举；顺序 = F1 下拉顺序，缺省项在前）
        public static readonly string[] Tokens = { ModernToken, ClassicToken, PlainToken };

        // 兼容别名：手改 cfg 的人可能写英文/近义词，认下来总比静默回落好（回落方向 = 新版）
        private static readonly string[] s_classicAliases = { ClassicToken, "经典版", "classic", "legacy", "old" };
        private static readonly string[] s_modernAliases = { ModernToken, "新", "modern", "new" };
        private static readonly string[] s_plainAliases = { PlainToken, "素", "素雅", "plain", "suzhen" };

        // 值 → 三态风格（**唯一判定入口**；未知/空/null 一律回落 Modern）。
        // 判断顺序无关（三组别名集合互不相交，由单测穷举锁住）；大小写与首尾空白宽容。
        public static Style ResolveStyle(string raw)
        {
            if (Matches(raw, s_classicAliases)) return Style.Classic;
            if (Matches(raw, s_plainAliases)) return Style.Plain;
            return Style.Modern;
        }

        // 派生便利函数：读代码时比 switch 直观（实现一律转调 ResolveStyle，不得重复解析字符串）
        public static bool IsClassic(string raw)
        {
            return ResolveStyle(raw) == Style.Classic;
        }

        public static bool IsPlain(string raw)
        {
            return ResolveStyle(raw) == Style.Plain;
        }

        // 值 → 规范化 token（日志/探针用；未知值返回 DefaultToken，绝不返回 null）
        public static string Normalize(string raw)
        {
            switch (ResolveStyle(raw))
            {
                case Style.Classic: return ClassicToken;
                case Style.Plain: return PlainToken;
                default: return ModernToken;
            }
        }

        // 值是否被认得（宿主可用于「玩家写错了」的提示；不影响渲染——渲染只认 ResolveStyle）
        public static bool IsRecognized(string raw)
        {
            return Matches(raw, s_classicAliases) || Matches(raw, s_modernAliases) || Matches(raw, s_plainAliases);
        }

        private static bool Matches(string raw, string[] tokens)
        {
            if (string.IsNullOrEmpty(raw)) return false;
            string v = raw.Trim();
            if (v.Length == 0) return false;
            for (int i = 0; i < tokens.Length; i++)
            {
                if (string.Equals(v, tokens[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // ---- 旧落地族（经典）桶宽表：真源 = git 7ec8d74:src/SoulRingVisual.cs 的 GroundHalfWidth ----
        //
        // 逐位原样搬来（勿"顺手优化"成公式：旧规格就是经验值，四桶依次 6.80 / 4.708 / 3.221 / 2.448 cm 半宽）：
        //   桶 0：i<=0（R=0.45m）      → w=0.06800（世界带宽 68.0mm）
        //   桶 1：i<=2（R=0.55/0.65m） → w=0.04708（世界带宽 57.5~68.0mm）
        //   桶 2：i<=5（R=0.75..0.95m）→ w=0.03221（世界带宽 53.7~68.0mm）
        //   桶 3：i>=6（R=1.05..1.25m）→ w=0.02448（世界带宽 57.1~68.0mm）
        // 旧版注释里的三条验证（原样保留，供对账）：
        //   贴图最外 r=0.90+0.02448=0.92448 < 0.995；世界最外缘 0.92448×1.25/0.90≈1.284m <= 1.29m；
        //   九环草地缝最小 0.0347m >= 0.03m。
        public const float LegacyHalfWidthBucket0 = 0.06800f;
        public const float LegacyHalfWidthBucket1 = 0.04708f;
        public const float LegacyHalfWidthBucket2 = 0.03221f;
        public const float LegacyHalfWidthBucket3 = 0.02448f;
        public const int LegacyBucketCount = 4;

        // 桶分界（旧实现与新版一致：i<=0 / i<=2 / i<=5 / i>=6）——两代只有**桶宽**不同，分桶不另写一份：
        // 转发 SoulRingGroundBandRules.BucketOf 保持「分桶唯一真源」，旧族只自带宽度表（工单口径：
        // 「不复用 Core 新规格真源」指的是预算/桶宽，不是要把分桶语义复制成第二份）。
        public static int LegacyBucketOf(int ringIndex)
        {
            return SoulRingGroundBandRules.BucketOf(ringIndex);
        }

        // 桶 → 旧族归一化半宽（越界桶钳回最近合法桶，语义与 SoulRingGroundBandRules.HalfWidthOf 的 D4 返修一致：
        // 既不返回 0 宽度让贴图退化成空带，也不抛异常——渲染路径不容忍崩溃）
        public static float LegacyHalfWidthOf(int bucket)
        {
            int b = SoulRingGroundBandRules.ClampBucket(bucket);
            if (b <= 0) return LegacyHalfWidthBucket0;
            if (b == 1) return LegacyHalfWidthBucket1;
            if (b == 2) return LegacyHalfWidthBucket2;
            return LegacyHalfWidthBucket3;
        }
    }
}
