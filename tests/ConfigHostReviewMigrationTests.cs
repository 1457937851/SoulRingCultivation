using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // forge-audit §4.9：cfg 键「允许玩家创造」→「服主审查」改名 + 值取反迁移的纯函数测试 +
    // forge_perm_no_create / KeyNoCreate 退役锁。
    // 宿主接线（DouluoDalu.MigrateHostReviewFlag 的调用顺序）是后续小单，本单只测纯函数 + 退役锁。
    // ============================================================================================
    public sealed class ConfigHostReviewMigrationTests
    {
        // ============================================================================================
        // A. 取反迁移纯函数（presence-based，幂等）
        // ============================================================================================

        [Fact]
        public void Migrate_LegacyTrue_BecomesNewFalse()
        {
            Assert.Equal(false, ConfigHostReviewMigrationRules.ResolveMigratedValue("true", newKeyPresent: false));
            Assert.Equal(false, ConfigHostReviewMigrationRules.ResolveMigratedValue("True", newKeyPresent: false));
        }

        [Fact]
        public void Migrate_LegacyFalse_BecomesNewTrue()
        {
            Assert.Equal(true, ConfigHostReviewMigrationRules.ResolveMigratedValue("false", newKeyPresent: false));
            Assert.Equal(true, ConfigHostReviewMigrationRules.ResolveMigratedValue("False", newKeyPresent: false));
        }

        [Fact]
        public void Migrate_LegacyKeyMissing_NoAction()
        {
            Assert.Null(ConfigHostReviewMigrationRules.ResolveMigratedValue(null, newKeyPresent: false));
        }

        [Fact]
        public void Migrate_NewKeyAlreadyPresent_DoesNotOverride()
        {
            // 幂等：新键已在场 ⇒ 新值优先，不覆盖（与键搬迁 PreferNewAndDropOld 同口径）
            Assert.Null(ConfigHostReviewMigrationRules.ResolveMigratedValue("true", newKeyPresent: true));
            Assert.Null(ConfigHostReviewMigrationRules.ResolveMigratedValue("false", newKeyPresent: true));
        }

        [Fact]
        public void Migrate_UnparseableLegacy_NoAction()
        {
            // fail-closed：老值无法解析为 bool ⇒ 不动作（保留出厂 true = 审查开启）
            Assert.Null(ConfigHostReviewMigrationRules.ResolveMigratedValue("", newKeyPresent: false));
            Assert.Null(ConfigHostReviewMigrationRules.ResolveMigratedValue("不是布尔", newKeyPresent: false));
        }

        [Fact]
        public void Migrate_OneZero_Aliases()
        {
            Assert.Equal(false, ConfigHostReviewMigrationRules.ResolveMigratedValue("1", newKeyPresent: false));
            Assert.Equal(true, ConfigHostReviewMigrationRules.ResolveMigratedValue("0", newKeyPresent: false));
        }

        [Fact]
        public void Constants_MatchSpec()
        {
            Assert.Equal("治理-创造权限", ConfigHostReviewMigrationRules.Section);
            Assert.Equal("允许玩家创造", ConfigHostReviewMigrationRules.LegacyKey);
            Assert.Equal("服主审查", ConfigHostReviewMigrationRules.NewKey);
            Assert.True(ConfigHostReviewMigrationRules.NewDefaultValue);
        }

        // ============================================================================================
        // B. forge_perm_no_create / KeyNoCreate 退役锁（§4.9：新语义下「全禁」选项消失，禁留旧文案）
        // ============================================================================================

        [Fact]
        public void Localization_ForgePermNoCreate_Retired()
        {
            // 键注册必须已删（剥注释后不得再出现该键名；注释里的「已退役」说明不计入靶面）
            string loc = SourceLockKit.StripComments(ReadSource("src", "Core", "Localization.cs"));
            Assert.DoesNotContain("forge_perm_no_create", loc);
        }

        [Fact]
        public void ForgePermission_KeyNoCreate_Retired()
        {
            // 常量必须已删（剥注释后不得再出现 KeyNoCreate；注释里的「已退役」说明不计入靶面）
            string perm = SourceLockKit.StripComments(ReadSource("src", "Core", "ForgePermission.cs"));
            Assert.DoesNotContain("KeyNoCreate", perm);
        }

        [Fact]
        public void Evaluate_NeverReturnsForgePermNoCreate()
        {
            // 全矩阵（含独特技黑名单五参重载）：ReasonKey 只能是 空串 / KeyDenied / LockReasonKey，
            // 绝不能是退役的 forge_perm_no_create。
            for (int s = 0; s < 2; s++)
            {
                for (int h = 0; h < 2; h++)
                {
                    for (int a = 0; a < 2; a++)
                    {
                        for (int p = 0; p < 2; p++)
                        {
                            bool isServer = s == 1, isHost = h == 1, isAdmin = a == 1, allow = p == 1;
                            ForgePermissionVerdict v = ForgePermission.Evaluate(isServer, isHost, isAdmin, allow);
                            AssertReasonKeyNeverNoCreate(v.ReasonKey);

                            ForgePermissionVerdict unique = ForgePermission.Evaluate(isServer, isHost, isAdmin, allow, "W16_A03a");
                            AssertReasonKeyNeverNoCreate(unique.ReasonKey);
                        }
                    }
                }
            }
        }

        private static void AssertReasonKeyNeverNoCreate(string reasonKey)
        {
            Assert.NotEqual("forge_perm_no_create", reasonKey);
            Assert.True(reasonKey == "" || reasonKey == ForgePermission.KeyDenied || reasonKey == ForgeUniqueSkillCatalog.LockReasonKey,
                "ReasonKey 只能是 空串 / KeyDenied / LockReasonKey，实际 " + reasonKey);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
