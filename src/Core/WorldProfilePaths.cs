using System;

namespace DouluoDalu
{
    // ============================================================================================
    // B1（2026-12-18，mp-world-store spec §2.1）：世界侧玩家档案 / 身份绑定表的文件落点与路径解析。
    // 纯字符串/路径拼接，零 Unity/BepInEx 依赖（DouluoDalu.Core.csproj 禁引原版程序集）⇒ 可离线 xUnit 直测。
    //
    // 为什么必须另开两个新文件（而不是扩 custom_skills.json）：注册表 codec 的 Serialize 只写
    // def_version/skills/version 三键，每次定义写入都整文件重写 ⇒ 新顶层区会被静默抹掉（spec §2.1 实证）。
    // 为什么把档案与绑定表分成两个文件：档案高频整文件重写，分离可把 IO 与损坏爆炸半径隔开
    // （档案损坏不连带丢归属证明，反之亦然）。
    // ============================================================================================

    /// <summary>世界侧玩家档案与身份绑定表的落点（与注册表同目录 <c>&lt;世界存档&gt;/DouluoDalu/</c>）。</summary>
    public static class WorldProfilePaths
    {
        /// <summary>全部玩家的世界魂档案文件名（15 键 data + 魂肴族 food + 元数据）。</summary>
        public const string ProfilesFileName = "world_profiles.json";

        /// <summary>身份绑定表文件名（token↔playerID + 冲突记录 + 解绑留痕）。</summary>
        public const string BindingsFileName = "world_bindings.json";

        /// <summary>损坏抢救备份后缀（<c>world_profiles.json.bak</c> / <c>world_bindings.json.bak</c>）。</summary>
        public const string CorruptBackupSuffix = ".bak";

        /// <summary>世界存档内的 Mod 目录名（与 <see cref="SkillRegistryPaths.FolderName"/> 同一口径）。</summary>
        public const string FolderName = SkillRegistryPaths.FolderName;

        /// <summary>
        /// 解析世界魂档案路径（<c>&lt;世界存档&gt;/DouluoDalu/world_profiles.json</c>）。
        /// <para>
        /// 判据逐字沿用 <see cref="SkillRegistryPaths.ResolveRegistryPath"/>：空串 / 非绝对路径一律返回 null
        /// （云端独占存档时 <c>Utils.GetSaveDataPath</c> 返回空串，原版会拼出 <c>/worlds_local/&lt;世界&gt;/</c>
        /// 相对根，落盘会写到盘符根，必须拒绝 —— 该口径原文见 SkillRegistrySync.cs 的注册表路径注释）。
        /// null ⇒ 上层按 spec §2.4 进 fail-closed 只读态（绝不回落角色侧）。
        /// </para>
        /// </summary>
        public static string ResolveProfilesPath(string worldSaveDirectory)
        {
            return CombineForWorld(worldSaveDirectory, ProfilesFileName);
        }

        /// <summary>解析身份绑定表路径（<c>&lt;世界存档&gt;/DouluoDalu/world_bindings.json</c>）；判据同上。</summary>
        public static string ResolveBindingsPath(string worldSaveDirectory)
        {
            return CombineForWorld(worldSaveDirectory, BindingsFileName);
        }

        /// <summary>损坏备份路径（<c>&lt;path&gt;.bak</c>）：保留原始字节供人工修复；null/空 ⇒ null。</summary>
        public static string ResolveCorruptBackupPath(string filePath)
        {
            return string.IsNullOrEmpty(filePath) ? null : filePath + CorruptBackupSuffix;
        }

        private static string CombineForWorld(string worldSaveDirectory, string fileName)
        {
            if (string.IsNullOrEmpty(worldSaveDirectory)) return null;
            if (!IsAbsolutePath(worldSaveDirectory)) return null;
            string sep = (worldSaveDirectory.EndsWith("/", StringComparison.Ordinal)
                          || worldSaveDirectory.EndsWith("\\", StringComparison.Ordinal)) ? "" : "/";
            return worldSaveDirectory + sep + FolderName + "/" + fileName;
        }

        /// <summary>
        /// 绝对路径判据（逐字镜像 <see cref="SkillRegistryPaths"/> 的同名私有实现，不引 IO 异常路径）：
        /// Unix 以斜杠或反斜杠开头；Windows 盘符形如 <c>C:/</c> 或 <c>C:\</c>（<c>C:x</c> 是盘符相对，不算）。
        /// </summary>
        private static bool IsAbsolutePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (path[0] == '/' || path[0] == '\\') return true;
            if (path.Length >= 3 && path[1] == ':' && (path[2] == '/' || path[2] == '\\')) return true;
            return false;
        }
    }
}
