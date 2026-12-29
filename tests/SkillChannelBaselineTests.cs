using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-10 refine#2（闸门 29113）基线零变化锁：真实 CSV 的两条引导技
    /// （`W01_A02` 万剑归宗 orbit_weapon_volley / `W02_A09` 斧刃风暴 channel_hold）在矩阵/充能/消耗/多段四面
    /// 必须**逐字段等于旧行为**——它们是「缺省 = 旧行为」契约的真实样本，不是人造行。
    /// </summary>
    public sealed class SkillChannelBaselineTests
    {
        private const string ActiveFile = "active_skill_defs.csv";

        private static readonly string[] ChannelSkillIds = { "W01_A02", "W02_A09" };

        private static Dictionary<string, ActiveSkillRowV2> LoadChannelRows()
        {
            string path = Path.Combine(RepoRoot(), "data", ActiveFile);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            var errors = new List<string>();
            List<ActiveSkillRowV2> rows = SkillCsvV2Parser.ParseActiveCsv(text, ActiveFile, errors);
            Assert.Empty(errors);

            var byId = new Dictionary<string, ActiveSkillRowV2>(StringComparer.Ordinal);
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i] != null && !string.IsNullOrEmpty(rows[i].SkillId)) byId[rows[i].SkillId] = rows[i];
            }
            return byId;
        }

        [Fact]
        public void BaselineCsv_MoveGate_KeepsHistoricLockMoveSemantics()
        {
            Dictionary<string, ActiveSkillRowV2> byId = LoadChannelRows();

            // W01_A02：lock_move=0（可自由移动）⇒ 不锁；W02_A09：lock_move=1 ⇒ 真锁
            SkillPrimitivePlan w01 = Compile(byId["W01_A02"]);
            SkillPrimitivePlan w02 = Compile(byId["W02_A09"]);

            Assert.False(w01.Delivery.LockMove);
            Assert.True(w02.Delivery.LockMove);

            Assert.Equal(SkillChannelMovePolicy.Free,
                SkillChannelMatrixRules.ResolveMoveGate(w01.Delivery.LockMove, w01.ChannelMatrix));
            Assert.False(SkillChannelMatrixRules.NeedsRootChannel(
                SkillChannelMatrixRules.ResolveMoveGate(w01.Delivery.LockMove, w01.ChannelMatrix)));

            Assert.Equal(SkillChannelMovePolicy.Locked,
                SkillChannelMatrixRules.ResolveMoveGate(w02.Delivery.LockMove, w02.ChannelMatrix));
            Assert.True(SkillChannelMatrixRules.NeedsRootChannel(
                SkillChannelMatrixRules.ResolveMoveGate(w02.Delivery.LockMove, w02.ChannelMatrix)));
        }

        [Fact]
        public void BaselineCsv_ChannelDurationKept()
        {
            Dictionary<string, ActiveSkillRowV2> byId = LoadChannelRows();
            Assert.Equal(6f, Compile(byId["W01_A02"]).Delivery.ChannelDuration, 3);
            Assert.Equal(15f, Compile(byId["W02_A09"]).Delivery.ChannelDuration, 3);
        }

        [Fact]
        public void BaselineCsv_ScaleByChannelCurve_IsIdentity()
        {
            Dictionary<string, ActiveSkillRowV2> byId = LoadChannelRows();
            foreach (string id in ChannelSkillIds)
            {
                SkillPrimitivePlan plan = Compile(byId[id]);
                for (int i = 0; i < plan.Payloads.Count; i++)
                {
                    // 无 Extras ⇒ 效果块曲线倍数恒 1（旧行为）
                    Assert.Equal(1f, SkillChannelMatrixRules.PayloadScale(plan.Extras, i, 6f), 4);
                }
            }
        }

        // ---------------- 帮助器 ----------------

        private static SkillPrimitivePlan Compile(ActiveSkillRowV2 row)
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);
            return plan;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
