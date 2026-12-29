namespace DouluoDalu
{
    // M5 兽武魂剖面（profile）取值白名单与合法性规则（纯 Core，零 Unity / BepInEx / Jotunn 引用）。
    // 本类只承载「取值合法性」与归一化，不写任何数值（微增益数值属 P2，避免与 07 常量表打架）。
    // - profile 白名单 = §P1-final 定位词汇集（含 Boss 变体），去重共 15 值；
    // - weakness_profile 白名单 6 值 = {敏攻,坦克,飞行,毒虫,法伤,特殊}；
    // - tri_*（tri_speed/tri_atkspd/tri_armor）3 值 = {高,中,低}。
    // 注：D1 拍板 B06 profile 只存「毒虫」不带括号注脚，「水演出」归 P2 演出/文档。
    public static class BeastProfileRules
    {
        public static readonly string[] ProfileValues =
        {
            "敏攻", "坦克", "敏攻冲锋", "特殊机动", "法伤AOE", "毒虫", "法伤",
            "敏攻穿刺", "火冲锋", "特殊飞行",
            "Boss敏攻", "Boss坦克", "Boss飞行", "Boss法伤", "Boss敏攻穿刺"
        };

        public static readonly string[] WeaknessValues =
        {
            "敏攻", "坦克", "飞行", "毒虫", "法伤", "特殊"
        };

        public static readonly string[] TriValues =
        {
            "高", "中", "低"
        };

        // 归一化：去首尾空白，null 归一为空串（与解析层 Trim 口径一致）
        public static string Normalize(string value)
        {
            return value == null ? "" : value.Trim();
        }

        public static bool IsKnownProfile(string value)
        {
            return Contains(ProfileValues, value);
        }

        public static bool IsKnownWeakness(string value)
        {
            return Contains(WeaknessValues, value);
        }

        public static bool IsKnownTri(string value)
        {
            return Contains(TriValues, value);
        }

        private static bool Contains(string[] values, string value)
        {
            if (value == null) return false;
            string v = value.Trim();
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] == v) return true;
            }
            return false;
        }
    }
}
