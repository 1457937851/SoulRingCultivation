using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>05c2 片：编辑会话撤销/重做命令栈 xUnit 契约（快照入栈 / undo / redo / 截断 redo / 去重 / 上限）。</summary>
    public sealed class SkillForgeHistoryTests
    {
        private static SkillDefV3 Def(string name, float cd)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "CUST_A", WuhunId = "W01", Name = name, School = "强攻", Cd = cd };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1";
            return def;
        }

        [Fact]
        public void Reset_EstablishesBaseline_NoUndoRedo()
        {
            var h = new SkillForgeHistory();
            h.Reset(Def("甲", 1f));
            Assert.Equal(1, h.Count);
            Assert.False(h.CanUndo);
            Assert.False(h.CanRedo);
        }

        [Fact]
        public void Record_Change_EnablesUndo()
        {
            var h = new SkillForgeHistory();
            h.Reset(Def("甲", 1f));
            h.Record(Def("甲", 2f));

            Assert.True(h.CanUndo);
            Assert.False(h.CanRedo);
        }

        [Fact]
        public void Undo_RestoresPreviousState_DeepCopy()
        {
            var h = new SkillForgeHistory();
            h.Reset(Def("甲", 1f));
            h.Record(Def("甲", 2f));

            SkillDefV3 undone;
            Assert.True(h.Undo(out undone));
            Assert.Equal(1f, undone.Cd);

            // 深拷贝：改恢复结果不影响栈内快照
            undone.Cd = 99f;
            SkillDefV3 redone;
            Assert.True(h.Redo(out redone));
            Assert.Equal(2f, redone.Cd);
        }

        [Fact]
        public void Redo_RestoresNextState()
        {
            var h = new SkillForgeHistory();
            h.Reset(Def("甲", 1f));
            h.Record(Def("甲", 2f));
            h.Record(Def("甲", 3f));

            SkillDefV3 u1, u2, r1;
            Assert.True(h.Undo(out u1));
            Assert.Equal(2f, u1.Cd);
            Assert.True(h.Undo(out u2));
            Assert.Equal(1f, u2.Cd);
            Assert.True(h.Redo(out r1));
            Assert.Equal(2f, r1.Cd);
        }

        [Fact]
        public void Record_AfterUndo_TruncatesRedo()
        {
            var h = new SkillForgeHistory();
            h.Reset(Def("甲", 1f));
            h.Record(Def("甲", 2f));
            h.Record(Def("甲", 3f));

            SkillDefV3 u;
            h.Undo(out u); // 回退到 2f，redo 指向 3f
            h.Record(Def("甲", 4f)); // 新改动截断 3f
            Assert.False(h.CanRedo);

            SkillDefV3 r;
            Assert.True(h.Undo(out r));
            Assert.Equal(2f, r.Cd);
        }

        [Fact]
        public void Record_SameState_NoOp()
        {
            var h = new SkillForgeHistory();
            h.Reset(Def("甲", 1f));
            Assert.False(h.Record(Def("甲", 1f))); // 与栈顶相同
            Assert.Equal(1, h.Count);
        }

        [Fact]
        public void Record_EnforcesLimit_DropsOldest()
        {
            var h = new SkillForgeHistory(3);
            h.Reset(Def("甲", 1f));
            h.Record(Def("甲", 2f));
            h.Record(Def("甲", 3f));
            h.Record(Def("甲", 4f));

            Assert.Equal(3, h.Count);
            SkillDefV3 d;
            h.Undo(out d); Assert.Equal(3f, d.Cd);
            h.Undo(out d); Assert.Equal(2f, d.Cd);
            Assert.False(h.CanUndo); // 最旧的 1f 已被丢弃
        }

        [Fact]
        public void Undo_WhenNoUndo_ReturnsFalse()
        {
            var h = new SkillForgeHistory();
            h.Reset(Def("甲", 1f));
            SkillDefV3 d;
            Assert.False(h.Undo(out d));
            Assert.Null(d);
        }
    }
}
