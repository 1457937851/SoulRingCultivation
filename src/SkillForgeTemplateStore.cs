using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // R3-b/C09 另存为模板本地持久化（BepInEx/config/skillforge-templates/，目录内一模板一文件）。
    // 阶段1 本地模板库（零指纹：不进 data/，与进房指纹/存档/ZDO/CSV 全无关）；服务器权威同步归 13 单。
    // 目录路径不二次实现：直接取 SkillForgeLibraryStore.ConfigFilePath 所在目录再挂子目录，
    //   配置目录解析（Paths.ConfigPath → GameRootPath 回退）仍只有一份真源。
    // 无目录 = 空模板库（首次安装，目录展示与旧行为完全一致）；读写失败 LogWarning 回落内存态，
    //   绝不抛异常崩游戏（SkillForgeLibraryStore / PhantomTuningStore 先例）。
    // ============================================================================================

    public static class SkillForgeTemplateStore
    {
        /// <summary>模板目录名（位于 BepInEx/config 下，与 com.douluodalu.skillforge.json 平级）。</summary>
        public const string DirectoryName = "skillforge-templates";

        private static readonly object s_lock = new object();
        private static readonly Encoding s_utf8NoBom = new UTF8Encoding(false);

        /// <summary>模板目录完整路径；配置目录取不到时返回 null（调用方静默跳过持久化）。</summary>
        public static string DirectoryPath
        {
            get
            {
                string libraryFile = SkillForgeLibraryStore.ConfigFilePath;
                if (string.IsNullOrEmpty(libraryFile)) return null;
                string dir = Path.GetDirectoryName(libraryFile);
                return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, DirectoryName);
            }
        }

        /// <summary>读取全部已落盘模板（插入序 = 文件名字典序；目录不存在返回空列表）。</summary>
        public static List<SkillTemplate> LoadAll()
        {
            lock (s_lock)
            {
                string dir = DirectoryPath;
                if (string.IsNullOrEmpty(dir)) return new List<SkillTemplate>();
                try
                {
                    List<string> warnings;
                    var templates = SkillForgeTemplateFile.LoadDirectory(dir, s_utf8NoBom, out warnings);
                    for (int i = 0; i < warnings.Count; i++)
                    {
                        if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] " + warnings[i]);
                    }
                    if (templates.Count > 0 && DouluoPlugin.Log != null)
                        DouluoPlugin.Log.LogInfo("[SkillForge] loaded " + templates.Count + " saved template(s) from " + dir);
                    return templates;
                }
                catch (Exception e)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 模板目录读取失败，回落内存态：" + e.Message);
                    return new List<SkillTemplate>();
                }
            }
        }

        /// <summary>删除单个本地模板文件（F11 本地模板自删）。返回是否真的删了文件；IO 异常记日志回落 false。</summary>
        public static bool Delete(string templateId)
        {
            if (string.IsNullOrEmpty(templateId)) return false;
            lock (s_lock)
            {
                string dir = DirectoryPath;
                if (string.IsNullOrEmpty(dir)) return false;
                try
                {
                    bool deleted = SkillForgeTemplateFile.Delete(dir, templateId);
                    if (deleted && DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[SkillForge] deleted template " + templateId + " from " + dir);
                    return deleted;
                }
                catch (Exception e)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 模板文件删除失败：" + e.Message);
                    return false;
                }
            }
        }

        /// <summary>保存/更新单个模板（按模板 ID upsert：文件名即 ID）。返回是否落盘成功。</summary>
        public static bool Save(SkillTemplate template)
        {
            if (template == null || string.IsNullOrEmpty(template.Id)) return false;
            lock (s_lock)
            {
                string dir = DirectoryPath;
                if (string.IsNullOrEmpty(dir)) return false;
                try
                {
                    SkillForgeTemplateFile.AtomicWrite(dir, template, s_utf8NoBom);
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[SkillForge] saved template " + template.Id + " to " + dir);
                    return true;
                }
                catch (Exception e)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 模板落盘失败：" + e.Message);
                    return false;
                }
            }
        }
    }
}
