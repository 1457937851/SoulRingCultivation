using System;

namespace DouluoDalu
{
    // ============================================================================================
    // F13 伤害数字分色（大反馈批 12 项修复堆叠链 · 第 8 项）——纯核心规则层：零 Unity / BepInEx 依赖，
    // xUnit 离线直断。宿主侧（src/DamageNumberColorPatches.cs）只按这里的判定去改 TMP 文字颜色。
    //
    // 为什么放纯层：
    //   「这串伤害数字该是什么颜色」是判据，可以离线证伪（各元素/并列/全 0/非玩家/口径 B 保留红黄灰）。
    //   主伤判据**不另写一套**：复用全仓单源 SoulWeaponRules.MainDamageType（把物理合计塞进 BluntValue、
    //   Slash/Pierce 传 0，其余五元素原样传），并列顺序与全仓「主伤类型」完全一致：
    //   blunt(物理) → slash → pierce → fire → frost → poison → lightning → spirit。
    //   ⇒ 物理优先于元素；元素之间按 火 → 冰 → 毒 → 雷 → 精神 取先出现。
    //
    // 颜色表（24-bit 0xRRGGBB，与 UnityEngine.Color 解耦；沿用 Core/BeastFormRules 的打包惯例）：
    //   物理 白 #FFFFFF / 火 #FF6138 (1, 0.38, 0.22) / 冰 #8CD9FF (0.55, 0.85, 1.00)
    //   雷 电光紫 #B873FF (0.72, 0.45, 1.00) / 毒 #99FF80 (0.60, 1.00, 0.50) / 精神 #D1DEF5 (0.82, 0.87, 0.96)
    //   雷选电光紫的硬理由：原版飘字全部颜色里没有紫（白/自伤红/灰/弱点黄/TooHard/Bonus橙/Heal绿/0灰），
    //   而亮黄会与原版「弱点」纯黄 (1,1,0) 撞脸（详见 .scratch/mp-bugs-2026-12-17/issues/23-damage-colors.md §④）。
    //
    // 口径 B（2026-12-17 尘批准按推荐）：**只染原版白数字**，保留自伤红 / 弱点黄 / 抗性·免疫灰 / "0" 灰。
    //   IsVanillaWhite 即这条口径的纯层判据（宿主在 AddInworldText Postfix 里先查当前颜色再决定改不改）。
    //
    // m_nonPlayer（非玩家伤害，如火堆/环境）不参与判定 ⇒ 全 0 时 MainDamageType 返回 None ⇒ 落物理白。
    // ============================================================================================
    public enum DamageNumberTint
    {
        Physical = 0,
        Fire = 1,
        Frost = 2,
        Lightning = 3,
        Poison = 4,
        Spirit = 5,
    }

    public static class DamageNumberColorRules
    {
        // ---------- cfg 键身份（宿主绑定行必须是字面量；这里只放节/键「身份」与出厂默认值）----------

        /// <summary>cfg 节名（既有 [战斗界面] 节，与 HUD 键同节）。</summary>
        public const string CfgSection = "战斗界面";

        /// <summary>cfg 键名：伤害数字分色。</summary>
        public const string CfgKeyEnabled = "伤害数字分色";

        /// <summary>出厂默认：开（纯本机视觉、每人自选；关掉 = 全部原版原色直通）。</summary>
        public const bool CfgDefaultEnabled = true;

        // ---------- 配色表（0xRRGGBB）----------

        public const int RgbPhysical = 0xFFFFFF;
        public const int RgbFire = 0xFF6138;
        public const int RgbFrost = 0x8CD9FF;
        public const int RgbLightning = 0xB873FF;
        public const int RgbPoison = 0x99FF80;
        public const int RgbSpirit = 0xD1DEF5;

        /// <summary>口径 B 的「原版白」容差（逐通道；原版白是精确 (1,1,1)，容差只为浮点往返安全）。</summary>
        public const float VanillaWhiteTolerance = 0.01f;

        /// <summary>
        /// 判色：入参是 <c>HitData.DamageTypes</c> 的六个口径（物理 = m_damage + m_blunt + m_slash + m_pierce +
        /// m_chop + m_pickaxe 已由调用方合成；其余五元素原样）。判据复用 <see cref="SoulWeaponRules.MainDamageType"/>。
        /// </summary>
        public static DamageNumberTint Resolve(float physical, float fire, float frost, float lightning, float poison, float spirit)
        {
            // 物理塞进 BluntValue（Slash/Pierce 传 0 不重复计）：并列时物理先于一切元素。
            var vector = new SoulWeaponRules.DamageVector(physical, 0f, 0f, fire, frost, poison, lightning, spirit);
            string main = SoulWeaponRules.MainDamageType(vector);
            switch (main)
            {
                case SoulWeaponRules.Fire: return DamageNumberTint.Fire;
                case SoulWeaponRules.Frost: return DamageNumberTint.Frost;
                case SoulWeaponRules.Lightning: return DamageNumberTint.Lightning;
                case SoulWeaponRules.Poison: return DamageNumberTint.Poison;
                case SoulWeaponRules.Spirit: return DamageNumberTint.Spirit;
                default: return DamageNumberTint.Physical; // blunt（物理合成）/ slash / pierce / none（全 0）
            }
        }

        /// <summary>元素色 0xRRGGBB。</summary>
        public static int Rgb(DamageNumberTint tint)
        {
            switch (tint)
            {
                case DamageNumberTint.Fire: return RgbFire;
                case DamageNumberTint.Frost: return RgbFrost;
                case DamageNumberTint.Lightning: return RgbLightning;
                case DamageNumberTint.Poison: return RgbPoison;
                case DamageNumberTint.Spirit: return RgbSpirit;
                default: return RgbPhysical;
            }
        }

        /// <summary>0xRRGGBB 的 R 通道 → 0..1 浮点（宿主转 UnityEngine.Color 用）。</summary>
        public static float Red(int rgb)
        {
            return ((rgb >> 16) & 0xFF) / 255f;
        }

        /// <summary>0xRRGGBB 的 G 通道 → 0..1 浮点。</summary>
        public static float Green(int rgb)
        {
            return ((rgb >> 8) & 0xFF) / 255f;
        }

        /// <summary>0xRRGGBB 的 B 通道 → 0..1 浮点。</summary>
        public static float Blue(int rgb)
        {
            return (rgb & 0xFF) / 255f;
        }

        /// <summary>
        /// 口径 B 判据：当前颜色是否原版白 (1,1,1)（逐通道容差 <see cref="VanillaWhiteTolerance"/>）。
        /// 只对原版白数字染色 ⇒ 玩家自伤红 (1,0,0) / 弱点黄 (1,1,0) / 抗性·免疫灰 (0.6,0.6,0.6) / "0" 灰 (0.5,0.5,0.5)
        /// 全部原样保留。
        /// </summary>
        public static bool IsVanillaWhite(float r, float g, float b)
        {
            return Math.Abs(r - 1f) < VanillaWhiteTolerance
                && Math.Abs(g - 1f) < VanillaWhiteTolerance
                && Math.Abs(b - 1f) < VanillaWhiteTolerance;
        }
    }
}
