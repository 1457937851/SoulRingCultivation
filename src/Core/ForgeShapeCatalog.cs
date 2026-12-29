using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // ForgeShapeCatalog：魂技工坊「重构后五层模型」的**两级造型目录**（128 项，目标态）
    // 唯一依据 = E:/tools/dd-backlog/skill-rewrite/spec-forge-ui-w2-vocab-2026-12-09.md §3（v1.0 定稿）。
    //
    // 三族（**全部派生自现役真源，禁手抄第二份名单**）：
    //   crescent  6   ← SkillQiGeometryRules.Codes 去掉 R（R 已并入片 1 spread=ring），原序 h,v,d,u,t,x
    //   vanilla  44   ← SkillVanillaProjectileCatalog.Entries（Wire = Prefab 小写）
    //   weapon   78   ← SkillVanillaWeaponCatalog.Entries（Wire = WritableOf(Prefab) 公开单源，
    //                   禁调 private ToWritableForm、禁手抄名单）
    //
    // 朝向校正（OrientationFixDeg）既是**元数据登记**，也已于片 4c-4 接上唯一运行时消费点：
    // SkillProjectiles.AttachWhitelistedVisual 的 orientationFixDegX 参数（武器路径取 OrientationFixOf(KindWeapon)
    // = −90，绕本地 X；原版投射物不传 = identity）；**仅用于投射物飞行 holder**——引导环绕期朝向由
    // orbit_facing 决定（设计 §35.6 三处协调，本批不动），不适用本字段。骨墙单件（CloneVanillaVisualTo）
    // 自有朝向，**不共用**本校正（禁顺手改）。个别 prefab 特例校正角端内目检后补登记（设计 §33.3 甲）。
    //
    // 铁律：元数据不可变；运行时只经 AttachWhitelistedVisual 消费（骨墙/orbit_facing 不在内）；零 catch（Gate b 棘轮）。
    // ============================================================================================

    /// <summary>造型目录的一项（不可变）。</summary>
    public sealed class ForgeShapeEntry
    {
        public ForgeShapeEntry(string kind, string wire, string label, string sourceRef, float? orientationFixDeg)
        {
            Kind = kind ?? "";
            Wire = wire ?? "";
            Label = label ?? "";
            SourceRef = sourceRef ?? "";
            OrientationFixDeg = orientationFixDeg;
        }

        /// <summary>类别（与 shape_kind 枚举逐字一致）：crescent / vanilla / weapon。</summary>
        public string Kind { get; }

        /// <summary>可写入形式（小写；月牙 = 几何码小写，原版 = prefab 小写，武器 = 蛇形小写）。</summary>
        public string Wire { get; }

        /// <summary>中文（月牙取设计 §32.2 名；两族取现役目录中文别名）。</summary>
        public string Label { get; }

        /// <summary>溯源：Unity 精确 prefab 名 / 几何码大写（禁改大小写）。</summary>
        public string SourceRef { get; }

        /// <summary>挂网格朝向校正（绕**本地 X** 的度数）：crescent = null（沿用现有逻辑）/ vanilla = 0 / weapon = −90。</summary>
        public float? OrientationFixDeg { get; }
    }

    /// <summary>造型目录（128 项，声明序：月牙 6 → 原版 44 → 武器 78）。</summary>
    public static class ForgeShapeCatalog
    {
        /// <summary>默认造型 wire = 月牙·横（片 1 meta 表 shape 行的 def）。</summary>
        public const string DefaultWire = "h";

        /// <summary>类别线名（与 shape_kind 枚举逐字一致；单源，禁在调用方另写小写映射）。</summary>
        public const string KindCrescent = "crescent";
        public const string KindVanilla = "vanilla";
        public const string KindWeapon = "weapon";

        /// <summary>全部造型（128 条，声明序）。</summary>
        public static IReadOnlyList<ForgeShapeEntry> All { get { return s_all; } }

        /// <summary>按类别过滤（顺序沿用声明序；未知类别返回空表）。</summary>
        public static IReadOnlyList<ForgeShapeEntry> OfKind(string kind)
        {
            var list = new List<ForgeShapeEntry>();
            for (int i = 0; i < s_all.Length; i++)
            {
                if (string.Equals(s_all[i].Kind, kind, StringComparison.Ordinal)) list.Add(s_all[i]);
            }
            return list;
        }

        /// <summary>朝向校正角（按族单源；未登记返回 null）。</summary>
        public static float? OrientationFixOf(string kind)
        {
            if (string.Equals(kind, KindCrescent, StringComparison.Ordinal)) return null;
            if (string.Equals(kind, KindVanilla, StringComparison.Ordinal)) return 0f;
            if (string.Equals(kind, KindWeapon, StringComparison.Ordinal)) return -90f;
            return null;
        }

        private static readonly ForgeShapeEntry[] s_all = BuildAll();

        private static ForgeShapeEntry[] BuildAll()
        {
            var list = new List<ForgeShapeEntry>(128);
            AddCrescents(list);
            AddVanilla(list);
            AddWeapons(list);
            return list.ToArray();
        }

        // ---- 月牙 6：几何码去 R，原序 h,v,d,u,t,x ----

        private static void AddCrescents(List<ForgeShapeEntry> list)
        {
            var codes = SkillQiGeometryRules.Codes;
            for (int i = 0; i < codes.Count; i++)
            {
                string code = codes[i];
                // R（环形扩散）已并入片 1 的 spread=ring，不是造型：目录不收。
                if (string.Equals(code, SkillQiGeometryRules.CodeR, StringComparison.Ordinal)) continue;
                list.Add(new ForgeShapeEntry(
                    KindCrescent,
                    code.ToLowerInvariant(),
                    CrescentLabel(code),
                    code,
                    OrientationFixOf(KindCrescent)));
            }
        }

        /// <summary>月牙中文名（设计 §32.2 定稿；未知码抛错，禁静默兜底造名）。</summary>
        private static string CrescentLabel(string code)
        {
            if (string.Equals(code, SkillQiGeometryRules.CodeH, StringComparison.Ordinal)) return "月牙·横";
            if (string.Equals(code, SkillQiGeometryRules.CodeV, StringComparison.Ordinal)) return "月牙·竖";
            if (string.Equals(code, SkillQiGeometryRules.CodeD, StringComparison.Ordinal)) return "月牙·斜\\";
            if (string.Equals(code, SkillQiGeometryRules.CodeU, StringComparison.Ordinal)) return "月牙·斜/";
            if (string.Equals(code, SkillQiGeometryRules.CodeT, StringComparison.Ordinal)) return "枪尖·直刺";
            if (string.Equals(code, SkillQiGeometryRules.CodeX, StringComparison.Ordinal)) return "交叉双片";
            throw new ArgumentOutOfRangeException("code", "未登记的月牙几何码：" + (code ?? ""));
        }

        // ---- 原版投射物 44：Wire = Prefab 小写（与 ParamOptions 口径一致）----

        private static void AddVanilla(List<ForgeShapeEntry> list)
        {
            var entries = SkillVanillaProjectileCatalog.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                list.Add(new ForgeShapeEntry(
                    KindVanilla,
                    e.Prefab.ToLowerInvariant(),
                    e.Alias,
                    e.Prefab,
                    OrientationFixOf(KindVanilla)));
            }
        }

        // ---- 武器 78：Wire = WritableOf(Prefab)（蛇形小写公开单源）----

        private static void AddWeapons(List<ForgeShapeEntry> list)
        {
            var entries = SkillVanillaWeaponCatalog.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                list.Add(new ForgeShapeEntry(
                    KindWeapon,
                    SkillVanillaWeaponCatalog.WritableOf(e.Prefab),
                    e.Alias,
                    e.Prefab,
                    OrientationFixOf(KindWeapon)));
            }
        }
    }
}
