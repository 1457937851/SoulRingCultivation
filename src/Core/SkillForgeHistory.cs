using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-05c2 编辑会话命令栈（撤销/重做，纯核心层，零 Unity / BepInEx / Harmony 引用）。
    // 快照式历史：每次控件改值 / 效果块增删排序后由编辑器把当前 SkillDefV3 快照入栈；
    // 快照 = 阶段存在标记前缀(2字符) + SkillDefV3Json 规范化 JSON 往返（与保存/同步同一真源），
    // undo/redo 恢复整份定义 + 阶段存在标记（M8-26c C1/D2 模块化卡片流）。
    // 口径：连续相同的状态不入栈（no-op）；undo 后新改动截断 redo 尾巴；栈深上限丢最旧。
    // 注意：def 含 NaN/Inf 浮点时 SkillDefV3Json.Serialize 抛 ArgumentException（编辑器数值字段
    // 经 SkillParamSyntax.TryParseNumber 拒绝 NaN/Inf，实际不可达；面板层再兜底拦截，本类不吞异常）。
    // ============================================================================================

    public sealed class SkillForgeHistory
    {
        private readonly List<string> _snapshots = new List<string>();
        private int _cursor = -1;
        private readonly int _limit;

        public SkillForgeHistory(int limit = 64)
        {
            _limit = limit < 2 ? 2 : limit;
        }

        public int Count { get { return _snapshots.Count; } }
        public bool CanUndo { get { return _cursor > 0; } }
        public bool CanRedo { get { return _cursor >= 0 && _cursor < _snapshots.Count - 1; } }

        /// <summary>清空历史并把当前定义作为基线快照（含清空 redo）。阶段标记默认全在。</summary>
        public void Reset(SkillDefV3 def)
        {
            Reset(def, new SkillForgeStagePresence());
        }

        /// <summary>清空历史并把当前定义+阶段标记作为基线快照（含清空 redo）。</summary>
        public void Reset(SkillDefV3 def, SkillForgeStagePresence presence)
        {
            _snapshots.Clear();
            _cursor = -1;
            Record(def, presence);
        }

        /// <summary>记录一个新状态；与栈顶相同则忽略。返回是否真的入栈。阶段标记默认全在。</summary>
        public bool Record(SkillDefV3 def)
        {
            return Record(def, new SkillForgeStagePresence());
        }

        /// <summary>记录一个新状态（定义 + 阶段标记）；与栈顶相同则忽略。返回是否真的入栈。</summary>
        public bool Record(SkillDefV3 def, SkillForgeStagePresence presence)
        {
            string json = Encode(presence, Serialize(def));
            if (_cursor >= 0 && string.Equals(_snapshots[_cursor], json, StringComparison.Ordinal)) return false;
            while (_snapshots.Count > _cursor + 1) _snapshots.RemoveAt(_snapshots.Count - 1);
            _snapshots.Add(json);
            _cursor = _snapshots.Count - 1;
            if (_snapshots.Count > _limit)
            {
                _snapshots.RemoveAt(0);
                _cursor--;
            }
            return true;
        }

        /// <summary>撤销一步，恢复栈顶前一状态；无可撤销返回 false。阶段标记忽略（向后兼容）。</summary>
        public bool Undo(out SkillDefV3 def)
        {
            SkillForgeStagePresence presence;
            return Undo(out def, out presence);
        }

        /// <summary>撤销一步，恢复栈顶前一状态（定义 + 阶段标记）；无可撤销返回 false。</summary>
        public bool Undo(out SkillDefV3 def, out SkillForgeStagePresence presence)
        {
            def = null;
            presence = new SkillForgeStagePresence();
            if (!CanUndo) return false;
            // 先恢复成功再移游标，失败游标不漂移
            SkillDefV3 restored;
            if (!TryRestore(_snapshots[_cursor - 1], out restored, out presence)) return false;
            _cursor--;
            def = restored;
            return true;
        }

        /// <summary>重做一步，恢复栈顶后一状态；无可重做返回 false。阶段标记忽略（向后兼容）。</summary>
        public bool Redo(out SkillDefV3 def)
        {
            SkillForgeStagePresence presence;
            return Redo(out def, out presence);
        }

        /// <summary>重做一步，恢复栈顶后一状态（定义 + 阶段标记）；无可重做返回 false。</summary>
        public bool Redo(out SkillDefV3 def, out SkillForgeStagePresence presence)
        {
            def = null;
            presence = new SkillForgeStagePresence();
            if (!CanRedo) return false;
            SkillDefV3 restored;
            if (!TryRestore(_snapshots[_cursor + 1], out restored, out presence)) return false;
            _cursor++;
            def = restored;
            return true;
        }

        private static string Serialize(SkillDefV3 def)
        {
            if (def == null) throw new ArgumentNullException("def");
            return SkillDefV3Json.Serialize(def);
        }

        /// <summary>快照编码 = 阶段标记 2 字符前缀 + 定义 JSON（前缀固定宽，无分隔符歧义）。</summary>
        private static string Encode(SkillForgeStagePresence presence, string json)
        {
            return (presence == null ? SkillForgeStagePresence.DefaultCode : presence.Encode()) + json;
        }

        private static bool TryRestore(string snapshot, out SkillDefV3 def, out SkillForgeStagePresence presence)
        {
            def = null;
            presence = new SkillForgeStagePresence();
            if (snapshot == null) return false;
            string json;
            if (snapshot.Length >= 2 && IsPresenceCode(snapshot[0]) && IsPresenceCode(snapshot[1]))
            {
                presence = SkillForgeStagePresence.Decode(snapshot.Substring(0, 2));
                json = snapshot.Substring(2);
            }
            else
            {
                json = snapshot; // 旧格式（无前缀）兜底，阶段标记默认全在
            }
            string error;
            return SkillDefV3Json.TryDeserialize(json, out def, out error);
        }

        private static bool IsPresenceCode(char c)
        {
            return c == 't' || c == 'f';
        }
    }
}
