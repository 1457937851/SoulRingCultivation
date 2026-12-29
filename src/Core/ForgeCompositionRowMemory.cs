using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// composition（伤害拆散）分段行的面板会话记忆（2026-12-18 尘需求：增删段）。
    /// 为什么需要：玩家点「＋ 加一段」多出来的**空白行不在 def 的 raw 里**，而面板每次成功编辑都会
    /// <c>RebuildParamPanel()</c> 从 raw 重画 ⇒ 得有一份轻量面板级状态记住「这块玩家想显示几行」。
    /// 口径：
    ///   · 只用 <see cref="List{T}"/> 存键值对（面板文件有「禁新增 Dictionary&lt; 影子索引」源码锁，且这里本就只有几项）；
    ///   · key = 定义实例 + 效果块下标 + 层 + 字段（换定义不命中 ⇒ 脏状态不串台）；
    ///   · 清零点由面板负责：切模板 / 分享码导入 / 效果块增删移或换种类 / 关掉拆散开关。
    /// 本类不碰 UI、不写定义，纯数据。
    /// </summary>
    public sealed class ForgeCompositionRowMemory
    {
        private readonly List<KeyValuePair<string, int>> _rows = new List<KeyValuePair<string, int>>();

        /// <summary>玩家对该块要求的显示行数；没记过（或 ≤0）⇒ 0 = 按已用段数走。</summary>
        public int RequestedRows(string key)
        {
            if (string.IsNullOrEmpty(key)) return 0;
            for (int i = 0; i < _rows.Count; i++)
            {
                if (string.Equals(_rows[i].Key, key, StringComparison.Ordinal)) return _rows[i].Value;
            }
            return 0;
        }

        /// <summary>记下该块要求的显示行数；<paramref name="rows"/> ≤ 0 ⇒ 忘掉这条（回到按已用段数）。</summary>
        public void SetRequestedRows(string key, int rows)
        {
            if (string.IsNullOrEmpty(key)) return;
            for (int i = 0; i < _rows.Count; i++)
            {
                if (!string.Equals(_rows[i].Key, key, StringComparison.Ordinal)) continue;
                if (rows <= 0) _rows.RemoveAt(i);
                else _rows[i] = new KeyValuePair<string, int>(key, rows);
                return;
            }
            if (rows > 0) _rows.Add(new KeyValuePair<string, int>(key, rows));
        }

        /// <summary>忘掉该块的记忆。</summary>
        public void Forget(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            for (int i = _rows.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_rows[i].Key, key, StringComparison.Ordinal)) _rows.RemoveAt(i);
            }
        }

        /// <summary>清空全部记忆（换定义 / 效果块增删移 / 换种类时调用）。</summary>
        public void Clear()
        {
            _rows.Clear();
        }

        /// <summary>当前记了多少条（诊断/自测用）。</summary>
        public int Count
        {
            get { return _rows.Count; }
        }
    }
}
