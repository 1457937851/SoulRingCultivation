namespace DouluoDalu
{
    // 自绘物品图标键的映射与合法性规则（纯 Core，零 Unity / BepInEx / Jotunn 引用）。
    // DdItemKind 枚举定义在 Unity 侧（src/JotunnItems.cs），本类只收字符串名，避免 Core 反向引用宿主类型。
    public static class IconKeyRules
    {
        // 键合法性：^[a-z0-9_]{1,64}$，防路径穿越（禁止 '/'、'.'、大写、空格与超长）。
        public static bool IsValidKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (key.Length > 64) return false;
            for (int i = 0; i < key.Length; i++)
            {
                char c = key[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_';
                if (!ok) return false;
            }
            return true;
        }

        // 相对路径拼接：Icons/<key>.png（DataPaths 只负责定位 Data/ 根，图标文件统一走 Icons/ 子目录）
        public static string RelativePath(string key)
        {
            if (!IsValidKey(key)) return null;
            return "Icons/" + key + ".png";
        }

        // 染色图标缓存复合键：`<key>#<r>|<g>|<b>`（RGB 用 R 格式 round-trip 序列化，无损区分任意两色）。
        // alpha 不参与（图标 alpha 只来自 PNG，tint 只乘 RGB）；供 ProcAssets.ResolveTinted 按 key+颜色分档缓存，
        // 与 Resolve 的单键缓存语义隔离。键非法返回 null（调用侧回退程序化图）。
        public static string TintedCacheKey(string key, float r, float g, float b)
        {
            if (!IsValidKey(key)) return null;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return key + "#" + r.ToString("R", inv) + "|" + g.ToString("R", inv) + "|" + b.ToString("R", inv);
        }

        // 魂骨 6 部位 → 图标键（未知部位返回 null，调用侧回退程序化图）
        public static string BoneIconKey(string slot)
        {
            if (slot == null) return null;
            switch (slot)
            {
                case "head": return "bone_head";
                case "torso": return "bone_torso";
                case "armL": return "bone_left_hand";
                case "armR": return "bone_right_hand";
                case "legL": return "bone_left_foot";
                case "legR": return "bone_right_foot";
            }
            return null;
        }

        // DdItemKind 字符串名 → 魂环瓶图标键（一次性聚环瓶 / 储环器两型）；其余类型返回 null。
        public static string BottleIconKey(string ddItemKindName)
        {
            if (ddItemKindName == null) return null;
            switch (ddItemKindName)
            {
                case "RingBottle": return "bottle_once";
                case "RingStorage": return "bottle_reusable";
            }
            return null;
        }

        // 魂食图标键规范化：food_<track>_<id>（track/id 一律小写；无对应 PNG → 永远走回退，语义不变）
        public static string FoodIconKey(string track, string recipeId)
        {
            string t = string.IsNullOrEmpty(track) ? "" : track.ToLowerInvariant();
            string id = string.IsNullOrEmpty(recipeId) ? "" : recipeId.ToLowerInvariant();
            return "food_" + t + "_" + id;
        }
    }
}
