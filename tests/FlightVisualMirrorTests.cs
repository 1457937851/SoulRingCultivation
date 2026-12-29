using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// A01（联机真身飞行镜像 dd_vis_fly）：Core 纯规则行为用例 + 宿主接线源码锁。
    /// tests 工程不引用插件程序集 ⇒ Unity 侧行为只能「Core 纯规则离线测 + 宿主源码锁 + 端内双客户端验收」。
    /// </summary>
    public sealed class FlightVisualMirrorTests
    {
        // ---------- 编解码（PlayerVisualZdoCodec） ----------

        [Fact]
        public void FlyingKey_EncodeDecodeRoundTrips_TrueAndFalse()
        {
            // 新键 true / false 都必须能原样往返（真身态 MorphMode=2）
            Assert.True(PlayerVisualZdoCodec.EncodeFlying(true, 2));
            Assert.True(PlayerVisualZdoCodec.DecodeFlying(PlayerVisualZdoCodec.EncodeFlying(true, 2), 2));
            Assert.False(PlayerVisualZdoCodec.EncodeFlying(false, 2));
            Assert.False(PlayerVisualZdoCodec.DecodeFlying(PlayerVisualZdoCodec.EncodeFlying(false, 2), 2));
        }

        [Fact]
        public void FlyingKey_NonTrueBodyAlwaysDecodesFalse()
        {
            // 边界：不在真身（MorphMode 0/1）时即便 m_flying 为 true 或 ZDO 里是 true，也必须忽略
            Assert.False(PlayerVisualZdoCodec.EncodeFlying(true, 0));
            Assert.False(PlayerVisualZdoCodec.EncodeFlying(true, 1));
            Assert.False(PlayerVisualZdoCodec.DecodeFlying(true, 0));
            Assert.False(PlayerVisualZdoCodec.DecodeFlying(true, 1));
            Assert.False(PlayerVisualZdoCodec.DecodeFlying(true, -1));
        }

        [Fact]
        public void FlyingKey_LegacyNineKeyWire_MissingKeyDecodesFalseWithoutThrow()
        {
            // 旧端（1.0.2 之前）ZDO 只有原 9 个键、没有 dd_vis_fly；宿主读侧走
            // zdo.GetBool(KeyFlying, false)，缺键回落 false，这里把该回落值送进 DecodeFlying：
            // 真身/非真身都必须得 false 且不抛异常（向后兼容）。
            bool missingKeyDefault = false;
            Assert.False(PlayerVisualZdoCodec.DecodeFlying(missingKeyDefault, 2));
            Assert.False(PlayerVisualZdoCodec.DecodeFlying(missingKeyDefault, 0));
            // 新字段缺省值同样必须是 false，与「缺键回落」口径一致
            Assert.False(new PlayerVisualState().Flying);
        }

        // ---------- 克隆体 flying 布尔裁决（BeastAnimRules.ResolveFlying） ----------

        [Fact]
        public void ResolveFlying_LocalSource_IgnoresRemoteMirrorState()
        {
            // 边界：客机自己的克隆体（本地源）直读 Source.m_flying，镜像即使给了相反值也不得覆盖
            Assert.True(BeastAnimRules.ResolveFlying(true, true, true, false));
            Assert.False(BeastAnimRules.ResolveFlying(true, false, true, true));
            Assert.True(BeastAnimRules.ResolveFlying(true, true, false, false));
            Assert.False(BeastAnimRules.ResolveFlying(true, false, false, true));
        }

        [Fact]
        public void ResolveFlying_RemoteSource_UsesMirrorWhenPresent_AndFallsBackOtherwise()
        {
            // 远端源：收到 dd_vis_fly 镜像态（true/false）就以镜像态为准
            Assert.True(BeastAnimRules.ResolveFlying(false, false, true, true));
            Assert.False(BeastAnimRules.ResolveFlying(false, false, true, false));
            // 尚未收到镜像态：回落原值（远端 Source.m_flying 恒 false，与改前一致）
            Assert.False(BeastAnimRules.ResolveFlying(false, false, false, true));
            Assert.True(BeastAnimRules.ResolveFlying(false, true, false, false));
        }

        // ---------- 宿主接线源码锁（tests 不引用插件程序集 ⇒ 只能锁源码接线 + 端内验证） ----------

        private const string Coop = "src/CoopSyncManager.cs";
        private const string Flight = "src/TrueBodyFlight.cs";
        private const string Anim = "src/BeastTrueFormAnim.cs";
        private const string Codec = "src/Core/PlayerVisualZdoCodec.cs";

        [Fact]
        public void SourceLock_WriteSide_WritesFlyingKey_AndFlightEdgesNotifyImmediately()
        {
            // 镜像写侧：4Hz 兜底写 dd_vis_fly（EncodeFlying 单源 + 比较后写）
            string write = MethodBody(Coop, "private static void WriteLocalVisualZdo(Player player, SoulState soul)");
            Assert.Contains("PlayerVisualZdoCodec.EncodeFlying(player.m_flying, morph)", write);
            Assert.Contains("zdo.GetBool(PlayerVisualZdoCodec.KeyFlying, false)", write);
            Assert.Contains("zdo.Set(PlayerVisualZdoCodec.KeyFlying, flying)", write);

            // 飞行边沿即时写：同一键、同一比较后写口径；非 owner 不写
            string notify = MethodBody(Coop, "public static void WriteLocalFlyingVisual(Player player)");
            Assert.Contains("zdo.GetBool(PlayerVisualZdoCodec.KeyFlying, false)", notify);
            Assert.Contains("zdo.Set(PlayerVisualZdoCodec.KeyFlying, flying)", notify);
            Assert.Contains("!nv.IsOwner()", notify);

            // 起飞/降落边沿真的调了即时写（翅起/落地不靠 4Hz 写拍碰运气）
            string flight = ReadSource(Flight);
            string tickFlying = SourceLockKit.ExtractMethodBody(flight, "private static void TickFlying(Player player, FlightState st)");
            Assert.Contains("if (!wasFlying) CoopSyncManager.WriteLocalFlyingVisual(player);", tickFlying);
            string writeFalse = SourceLockKit.ExtractMethodBody(flight, "private static void WriteFlyingFalse(Player player, string why)");
            Assert.Contains("if (wasFlying) CoopSyncManager.WriteLocalFlyingVisual(player);", writeFalse);
        }

        [Fact]
        public void SourceLock_ReadSide_ConsumesFlyingKey_AndFeedsSetRemoteFlying()
        {
            // 镜像读侧：GetBool 缺省 false（旧 9 键报文不崩）+ DecodeFlying 只在真身态置位
            string read = MethodBody(Coop, "public static PlayerVisualState ReadVisualZdo(Player player, SoulState fallbackLocalSoul = null)");
            Assert.Contains("zdo.GetBool(PlayerVisualZdoCodec.KeyFlying, false)", read);
            Assert.Contains("PlayerVisualZdoCodec.DecodeFlying(storedFlying, morphMode)", read);

            // 消费点：远端分支内、SyncRemoteVisual 之后把 state.Flying 喂给驱动
            string tick = MethodBody(Coop, "public static void TickVisualMirror(Player localPlayer, SoulState localSoul)");
            int remoteBranchAt = tick.IndexOf("if (p != localPlayer)", StringComparison.Ordinal);
            int syncAt = remoteBranchAt >= 0
                ? tick.IndexOf("BeastMorph.SyncRemoteVisual(p, state);", remoteBranchAt, StringComparison.Ordinal)
                : -1;
            int feedAt = remoteBranchAt >= 0
                ? tick.IndexOf("DdTrueFormAnimDriver.SetRemoteFlying(p, state.Flying);", remoteBranchAt, StringComparison.Ordinal)
                : -1;
            Assert.True(remoteBranchAt > 0 && syncAt > remoteBranchAt && feedAt > syncAt,
                "SetRemoteFlying 必须在远端分支内、紧跟 SyncRemoteVisual 之后把 state.Flying 喂入");

            string driver = ReadSource(Anim);
            string setBody = SourceLockKit.ExtractMethodBody(driver, "public static bool SetRemoteFlying(Player source, bool flying)");
            Assert.Contains("source == Player.m_localPlayer", setBody);
            Assert.Contains("DriverForSource(source)", setBody);
            Assert.Contains("BeastMorph.TrueFormDriver(source)", setBody);
            Assert.Contains("driver._remoteFlying = flying;", setBody);
            Assert.Contains("driver._hasRemoteFlying = true;", setBody);

            // Update：保留既有直写通道行，并改成 ResolveFlying 裁决（本地源不读镜像）
            string update = SourceLockKit.ExtractMethodBody(driver, "private void Update()");
            Assert.Contains("bool srcFlying = Source.m_flying;", update);
            Assert.Contains("BeastAnimRules.ResolveFlying(", update);
            Assert.Contains("Source == Player.m_localPlayer", update);

            // 克隆体晚到：Start 用镜像态作边沿基准（不误打起飞 trigger）
            string start = SourceLockKit.ExtractMethodBody(driver, "private void Start()");
            Assert.Contains("if (Source != null && Source != Player.m_localPlayer && _hasRemoteFlying) _wasFlying = _remoteFlying;", start);
        }

        [Fact]
        public void SourceLock_FlightVisualPath_AddsNoRpcAndNoCatch()
        {
            // 方案 A：复用既有 4Hz ZDO 镜像，零新增 RPC；且新入口零新增 catch（Gate b 基线要求）
            string notify = MethodBody(Coop, "public static void WriteLocalFlyingVisual(Player player)");
            string setBody = MethodBody(Anim, "public static bool SetRemoteFlying(Player source, bool flying)");
            string[] bodies = new[] { notify, setBody };
            for (int i = 0; i < bodies.Length; i++)
            {
                Assert.DoesNotContain("InvokeRoutedRPC", bodies[i]);
                Assert.DoesNotContain("ZRoutedRpc", bodies[i]);
                Assert.DoesNotContain("Register", bodies[i]);
                Assert.DoesNotContain("catch", bodies[i]);
            }

            // 新键只追加在 codec 常量末尾，既有键名不动
            string codec = ReadSource(Codec);
            Assert.Contains("public const string KeyFlying = \"dd_vis_fly\";", codec);
            Assert.Contains("public const string KeyHealthRatio = \"dd_vis_hp\";", codec);
            Assert.Contains("public const string KeyPose = \"dd_vis_pose\";", codec);
        }

        // ---------- helpers ----------

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadSource(string rel)
        {
            string path = Path.Combine(RepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar));
            return SourceLockKit.StripComments(new UTF8Encoding(false).GetString(File.ReadAllBytes(path)))
                .Replace("\r\n", "\n");
        }

        private static string MethodBody(string rel, string signature)
        {
            return SourceLockKit.ExtractMethodBody(ReadSource(rel), signature);
        }
    }
}
