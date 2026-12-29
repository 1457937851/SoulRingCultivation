namespace DouluoDalu
{
    /// <summary>
    /// 四张核心数据表白名单的**唯一真源**（M3 工单 09 收口）。
    /// `Data/` 下的核心 CSV 必须且仅含这 4 张（音效另走 `Data/Sounds/*.wav`；内置技能库等非 CSV 随包资产
    /// 另立 <see cref="BuiltinLibraryFiles"/>，不属四表口径）；
    /// 进房指纹、SelfTest 健康检查、发包白名单、Gate e 双 zip 必含项与端内回归指纹断言全部消费这一份清单。
    /// **顺序敏感**：`CoopSyncManager` 按此顺序拼接进房指纹输入串，严禁重排（重排会改变指纹哈希并破坏联机握手）。
    /// </summary>
    public static class CoreTableCatalog
    {
        public static readonly string[] CoreTableFiles =
        {
            "wuhun.csv",
            "active_skill_defs.csv",
            "passive_skill_defs.csv",
            "skill_presentation.csv"
        };

        /// <summary>
        /// 内置技能库文件清单（全面工坊化波 0 · S1a，分叉 D1 裁决）：`Data/` 下**不是 CSV** 的随包只读数据资产。
        /// 与 <see cref="CoreTableFiles"/> 严格分离的三条理由（规格 §3.1 硬约束）：
        ///   ① 四表清单被 `dev/build.ps1` / `dev/check.ps1`「解析结果不是 4 张表即抛」与 GateTool 八项互审按 4 张硬校；
        ///   ② Gate c（check-data-v2）只校验四表 + `Data/Sounds/*.wav`，内置库不属该口径；
        ///   ③ 换包面与指纹口径不同：内置库进 Gate e 必含清单 + 进房指纹，但不参与 CSV 字节对比。
        /// **禁止在别处硬编码文件名**（源码锁 L1：内置库文件名字面量全 `src/` 恰 1 处，即本清单唯一一项）：
        /// 宿主 `DataPaths.BuiltinLibraryFiles` 原样转发，`dev/build.ps1` / `dev/check.ps1` 从本文件解析。
        /// **顺序敏感**：指纹输入按此顺序追加在四表之后，严禁重排。
        /// </summary>
        public static readonly string[] BuiltinLibraryFiles =
        {
            "skill_baseline_v4.json"
        };
    }
}
