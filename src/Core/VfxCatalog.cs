namespace DouluoDalu
{
    /// <summary>
    /// 旋转法阵随包素材键有序清单的**唯一真源**（常驻领域 / 陷阱 / 引导 · 旋转法阵特效 Slice 1 + 瞬时范围纹样 Slice 13 + 元素纹层）。
    /// 键值对应 `Data/Vfx/&lt;key&gt;.png` 黑底白线 PNG，
    /// 共 15 键 = 骨架 4 键（领域 / 陷阱 / 引导 / 自身）+ 元素徽章 5 键（火 / 冰 / 雷 / 毒 / 中性兜底）
    /// + 瞬时范围纹样 2 键（直线 / 扇形）+ 元素纹层 4 键（火 / 冰 / 雷 / 毒，本地自己视角叠加纹样）。
    /// 【2026-12-22 自身法阵】末尾追加 `skeleton_self`（15 键）：`support` 预设 → `PresetShapeKind.SelfCircle`
    /// → `SpawnSelfCircleFlash` → `ZoneCircleVfx.Spawn(host, radius, "self", element)`；前 14 键顺序不变。
    /// 与 `data/Icons/` 的 71 键硬锁**互相独立**（本目录单独走自己的清单与打包 fail-closed 校验，不动 Icons）。
    /// 法阵素材不进联机进房指纹（指纹只取四表 + 内置库），旧包缺图不被握手拒 ⇒ 随包资源变属换包边界、由发布链 bump 版本号。
    /// **顺序敏感**：`dev/build.ps1` / `dev/check.ps1` / GateTool `check-table-whitelist` 与本类测试均按此顺序核对，严禁重排。
    /// </summary>
    public static class VfxCatalog
    {
        /// <summary>键清单硬张数（GateTool / build.ps1 / check.ps1 / 测试均按此数字做 fail-closed 断言）。</summary>
        public const int ExpectedKeyCount = 15;

        public static readonly string[] VfxKeys =
        {
            // ---- 骨架 3 键（按类型：领域 / 陷阱 / 引导）----
            "skeleton_zone", "skeleton_trap", "skeleton_channel",

            // ---- 元素徽章 5 键（4 元素 + 中性兜底）----
            "emblem_fire", "emblem_frost", "emblem_lightning", "emblem_poison", "emblem_neutral",

            // ---- 瞬时范围纹样 2 键（Slice 13：直线 / 扇形）----
            "skeleton_line", "skeleton_cone",

            // ---- 元素纹层 4 键（本地自己视角叠加纹样：火 / 冰 / 雷 / 毒）----
            "element_fire", "element_frost", "element_lightning", "element_poison",

            // ---- 自身法阵 1 键（2026-12-22：support 预设 → SelfCircle，八瓣莲花阵图）----
            "skeleton_self",
        };

        /// <summary>键合法性：^[a-z0-9_]{1,64}$，防路径穿越（禁止 '/'、'.'、大写、空格与超长；与 IconKeyRules 同规则）。</summary>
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

        /// <summary>相对路径拼接：`Vfx/&lt;key&gt;.png`（键非法返回 null；DataPaths.VfxFile 消费）。</summary>
        public static string RelativePath(string key)
        {
            if (!IsValidKey(key)) return null;
            return "Vfx/" + key + ".png";
        }

        /// <summary>键是否在真源清单内（Ordinal 精确匹配）。</summary>
        public static bool Contains(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < VfxKeys.Length; i++)
            {
                if (string.Equals(VfxKeys[i], key, System.StringComparison.Ordinal)) return true;
            }
            return false;
        }
    }
}
