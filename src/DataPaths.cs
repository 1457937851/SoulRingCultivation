using System.IO;

namespace DouluoDalu
{
    // 统一从插件 DLL 同级目录定位 Data/ 与 Data/Sounds/，消除插件子目录名称硬编码
    public static class DataPaths
    {
        /// <summary>
        /// M2 四表真源的文件名清单：`Data/` 下的核心 CSV 必须且仅含这 4 张（音效另走 `Data/Sounds/*.wav`；
        /// 内置技能库等非 CSV 随包资产另立下方 `BuiltinLibraryFiles`，不属四表口径）。
        /// 直接转发 `CoreTableCatalog.CoreTableFiles` 唯一真源（M3 工单 09）：
        /// `dev/build.ps1` 发包白名单、`dev/check.ps1` Gate e 双 zip 必含项、GateTool 门禁互审与端内回归指纹断言
        /// 均由 GateTool `check-table-whitelist` 强制与此清单互审一致；
        /// SelfTest 健康检查与进房指纹共用这一份，避免两处清单漂移（漏一张表 → 指纹不一致 → 朋友进不了房）。
        /// </summary>
        public static readonly string[] CoreTableFiles = CoreTableCatalog.CoreTableFiles;

        /// <summary>
        /// 内置技能库文件名清单（全面工坊化波 0 · S1a）：原样转发 `CoreTableCatalog.BuiltinLibraryFiles` 唯一真源。
        /// 宿主侧唯一用法 = `DataFile(BuiltinLibraryFiles[0])` 取路径后交 `SkillBaselineFile.Load`（只读随包资产：
        /// 不进 config、不进任何写链、没有 Reload，换包即新文件）。
        /// **禁止在宿主手写文件名**（源码锁 L1：内置库文件名字面量全 `src/` 恰 1 处，在 Core 清单里）。
        /// </summary>
        public static readonly string[] BuiltinLibraryFiles = CoreTableCatalog.BuiltinLibraryFiles;

        public static string PluginDirectory
        {
            get
            {
                string loc = typeof(DouluoPlugin).Assembly.Location;
                if (string.IsNullOrEmpty(loc)) return null;
                return Path.GetDirectoryName(loc);
            }
        }

        public static string DataDirectory
        {
            get
            {
                string dir = PluginDirectory;
                return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, "Data");
            }
        }

        public static string SoundsDirectory
        {
            get
            {
                string dataDir = DataDirectory;
                return string.IsNullOrEmpty(dataDir) ? null : Path.Combine(dataDir, "Sounds");
            }
        }

        public static string DataFile(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return null;
            string dataDir = DataDirectory;
            return string.IsNullOrEmpty(dataDir) ? null : Path.Combine(dataDir, fileName);
        }

        public static string SoundFile(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return null;
            string soundsDir = SoundsDirectory;
            return string.IsNullOrEmpty(soundsDir) ? null : Path.Combine(soundsDir, fileName);
        }

        public static string IconsDirectory
        {
            get
            {
                string dataDir = DataDirectory;
                return string.IsNullOrEmpty(dataDir) ? null : Path.Combine(dataDir, "Icons");
            }
        }

        /// <summary>自绘物品图标文件路径：`Data/Icons/&lt;key&gt;.png`（键非法或缺失返回 null，键真源见 IconKeyRules.RelativePath）。</summary>
        public static string IconFile(string iconKey)
        {
            string rel = IconKeyRules.RelativePath(iconKey);
            if (rel == null) return null;
            string dataDir = DataDirectory;
            return string.IsNullOrEmpty(dataDir) ? null : Path.Combine(dataDir, rel);
        }

        /// <summary>旋转法阵随包素材目录：`Data/Vfx/`（键真源见 VfxCatalog.VfxKeys；与 Data/Icons 互相独立）。</summary>
        public static string VfxDirectory
        {
            get
            {
                string dataDir = DataDirectory;
                return string.IsNullOrEmpty(dataDir) ? null : Path.Combine(dataDir, "Vfx");
            }
        }

        /// <summary>旋转法阵素材文件路径：`Data/Vfx/&lt;key&gt;.png`（键非法或缺失返回 null，键真源见 VfxCatalog.RelativePath）。</summary>
        public static string VfxFile(string vfxKey)
        {
            string rel = VfxCatalog.RelativePath(vfxKey);
            if (rel == null) return null;
            string dataDir = DataDirectory;
            return string.IsNullOrEmpty(dataDir) ? null : Path.Combine(dataDir, rel);
        }

        public static bool TryResolveDataFile(string fileName, string callerTag, out string path)
        {
            path = DataFile(fileName);
            if (!string.IsNullOrEmpty(path) && File.Exists(path)) return true;

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogWarning("[" + callerTag + "] missing data file: " + (path ?? fileName));
            }
            return false;
        }
    }
}
