using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 祭坛显示名**单源**（S13 任务2；尘 2026-12-17 拍板「觉醒祭坛改名叫武魂祭坛」＋ M2 实核双名不一致）
    //
    // 为什么单抽：原本显示名散在多处（Localization.cs 的 6 条键值 + JotunnItems.cs 自建件 m_name /
    //   PieceConfig.Name / m_description 3 处 + AwakenRerollRules.cs 的未觉醒原因 1 处），改名后出现过
    //   「锤子菜单叫武魂祭坛、悬停与小地图引脚仍叫觉醒祭坛」的分叉。现在全部从本类取，禁再写散字面量。
    //
    // ★ 只给**显示名**用：prefab 名是存档身份与世界生成锚点，禁止与显示名混用或改名——
    //   · 自建件 prefab 名 = `JotunnItems.AltarPieceName = "DdSimpleAwakenAltar"`（已放置祭坛的 ZDO 身份）；
    //   · 天然祭坛 = 运行时程序化生成的 GameObject `AwakenAltar.NaturalObjectName = "dd_natural_awaken_altar"`，
    //     与自建件共用交互组件 `DdAwakenAltar`（MonoBehaviour，非 prefab 名）。
    //
    // 纯常量类：零 UnityEngine / BepInEx / Jotunn 引用，离线可测。
    // ============================================================================================
    public static class AwakenAltarNaming
    {
        /// <summary>中文显示名（尘拍板原话「武魂祭坛」）。锤子菜单 / 已放置件名 / 悬停 / 小地图引脚 / 提示文案统一用它。</summary>
        public const string DisplayNameZh = "武魂祭坛";

        /// <summary>英文显示名（与 Localization 表英文列同用；武魂统一译作 Martial Soul）。</summary>
        public const string DisplayNameEn = "Martial Soul Altar";
    }
}
