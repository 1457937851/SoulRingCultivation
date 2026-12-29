using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// R-s1b xUnit：幻影（`SpiritPhantom`）自造孤儿 `LightFlicker` 的 NRE 静态定案锁。
    ///
    /// 事故链（端内实证 + 静态定案）：`dd_beastform` / `dd_setsoul` → `SpiritPhantom.Show` → `PhantomState.Spawn`
    /// 在 `staging.SetActive(false)` 下克隆 → `PrepareClone`（真身共用，不碰 Light）→ **我们自己的**
    /// `StripPhantomResidueComponents` 把 `Light` 全部 `DestroyImmediate`，却没剥同节点的 `LightFlicker`
    /// → `staging.SetActive(true)` 瞬间 `LightFlicker.Awake` 里 `m_light = GetComponent&lt;Light&gt;()` 为 null ⇒ NRE。
    ///
    /// ⑧′ G 轮裁决追加（2026-12-15）：同型漏剥 `LightLod`（Valheim 光 LOD 驱动件，同样依赖 Light）：
    /// 真身入场（B15/B20 dd_truebody → BeastForm.Enter → SpiritPhantom.Show）三次触发 `LightLod.Awake` 空引用 NRE。
    /// 修法：`LightLod` 与 `LightFlicker` 同批、先于 `Light` 摘除（驱动件先走，不留孤儿）。
    ///
    /// 所以本锁钉三件事（结构 + 顺序 + 真身红线），运行时「NRE 不再出现」由快速兽真身检查兜底：
    ///   ① 同一 strip pass 里 `LightFlicker`、`LightLod` 与 `Light` 都必须被剥；
    ///   ② 顺序：先摘驱动件（LightFlicker / LightLod）再摘被驱动件（Light），且整段剥离在 `staging.SetActive(true)` 之前；
    ///   ③ 真身红线：`DdTrueFormAnimDriver.PrepareClone` 不得复用本 pass、不得碰 `Light*`
    ///      （真身路径是「不剥光」，改它 = 改真身行为）。
    /// </summary>
    public sealed class PhantomResidueStripLockTests
    {
        private const string StripSignature = "private static void StripPhantomResidueComponents(GameObject go)";
        private const string SpawnSignature = "public static PhantomState Spawn(Player p, string soulId, int sndByte, int poseByte)";
        private const string PrepareCloneSignature = "public static void PrepareClone(GameObject clone)";

        [Fact]
        public void StripPass_StripsLightFlickerTogetherWithLight()
        {
            // 剔注释后断言（解释性中文注释里也写着这些token，进靶面会把锁变成假绿）
            string body = SourceLockKit.ExtractMethodBodyCode(PhantomSource(), StripSignature);

            Assert.Contains("GetComponentsInChildren<LightFlicker>(true)", body);
            Assert.Contains("GetComponentsInChildren<Light>(true)", body);
            // 两个组件都必须真被销毁（不是只查存在）
            int flickerStrip = body.IndexOf("GetComponentsInChildren<LightFlicker>(true)", StringComparison.Ordinal);
            int flickerDestroy = body.IndexOf("DestroyImmediate(flickers[i])", StringComparison.Ordinal);
            int lightStrip = body.IndexOf("GetComponentsInChildren<Light>(true)", StringComparison.Ordinal);
            int lightDestroy = body.IndexOf("DestroyImmediate(lights[i])", StringComparison.Ordinal);

            Assert.True(flickerStrip >= 0 && flickerDestroy > flickerStrip, "LightFlicker 必须逐个 DestroyImmediate（留一个就是孤儿）");
            Assert.True(lightStrip >= 0 && lightDestroy > lightStrip, "Light 必须逐个 DestroyImmediate");
            // 先摘驱动件再摘被驱动件：顺序反了在本 pass 里虽然同帧仍安全，但语义必须是「不靠运气」
            Assert.True(flickerStrip < lightStrip, "顺序必须是先摘 LightFlicker 再摘 Light（驱动件先走，避免自造孤儿的时窗）");
        }

        [Fact]
        public void StripPass_StripsLightLodTogetherWithLight()
        {
            // G 轮 NRE 实证（LightLod.Awake → SpiritPhantom.Spawn:1140）：LightLod 与 LightFlicker 同型孤儿，
            // 必须同批剥除且先于 Light。
            string body = SourceLockKit.ExtractMethodBodyCode(PhantomSource(), StripSignature);

            Assert.Contains("GetComponentsInChildren<LightLod>(true)", body);
            int lodStrip = body.IndexOf("GetComponentsInChildren<LightLod>(true)", StringComparison.Ordinal);
            int lodDestroy = body.IndexOf("DestroyImmediate(lods[i])", StringComparison.Ordinal);
            int lightStrip = body.IndexOf("GetComponentsInChildren<Light>(true)", StringComparison.Ordinal);
            Assert.True(lodStrip >= 0 && lodDestroy > lodStrip, "LightLod 必须逐个 DestroyImmediate（留一个就是孤儿）");
            Assert.True(lightStrip >= 0 && lodStrip < lightStrip, "顺序必须是先摘 LightLod 再摘 Light（驱动件先走）");
        }

        [Fact]
        public void StripPass_RunsInInactiveStaging_BeforeActivation()
        {
            string spawn = SourceLockKit.ExtractMethodBodyCode(PhantomSource(), SpawnSignature);

            int deactivate = spawn.IndexOf("staging.SetActive(false)", StringComparison.Ordinal);
            int instantiate = spawn.IndexOf("UnityEngine.Object.Instantiate(vis.gameObject", StringComparison.Ordinal);
            int strip = spawn.IndexOf("StripPhantomResidueComponents(go)", StringComparison.Ordinal);

            Assert.True(deactivate >= 0, "staging 必须显式非激活（挂起 Awake 才允许剥离）");
            Assert.True(instantiate > deactivate, "必须先关激活再实例化");
            Assert.True(strip > instantiate, "剥离必须在克隆之后");
            // 剥离之后**下一次** SetActive(true) 才能激活（中间不许有更早的激活点）
            int activate = spawn.IndexOf("staging.SetActive(true)", strip, StringComparison.Ordinal);
            Assert.True(activate > strip, "剥离必须发生在 staging.SetActive(true) 之前，否则 Awake 已经跑过、剥了也没用");
            Assert.Equal(-1, spawn.IndexOf("staging.SetActive(true)", 0, strip));
        }

        [Fact]
        public void StripPass_HasSingleCallSite_AndTrueFormPrepareCloneNeverUsesIt()
        {
            string phantom = SourceLockKit.StripComments(PhantomSource());

            // 单一消费点：本 pass 只服务幻影（真身路径不许借道）
            Assert.Equal(1, CountOf(phantom, "StripPhantomResidueComponents(go)"));

            // 真身红线：PrepareClone 与真身共用，不得复用幻影的全剥 pass，也不得碰 Light / LightFlicker
            string prepare = SourceLockKit.ExtractMethodBodyCode(TrueFormSource(), PrepareCloneSignature);
            Assert.DoesNotContain("StripPhantomResidueComponents", prepare);
            Assert.DoesNotContain("LightFlicker", prepare);
            Assert.DoesNotContain("LightLod", prepare);
            Assert.DoesNotContain("GetComponentsInChildren<Light>", prepare);
        }

        [Fact]
        public void Evidence_IsWrittenIntoTheSource()
        {
            // 「为什么必须同剥」的实证写进源码，别让后人以为是拍脑袋（范式同 SkillVanillaVisualCloneTests）
            string phantom = PhantomSource();
            Assert.Contains("assembly_valheim.dll", phantom);
            Assert.Contains("非序列化字段", phantom);
            Assert.Contains("GetComponent&lt;Light&gt;()", phantom);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static string PhantomSource()
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), "src", "SpiritPhantom.cs"));
        }

        private static string TrueFormSource()
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), "src", "BeastTrueFormAnim.cs"));
        }

        private static int CountOf(string haystack, string needle)
        {
            int count = 0;
            int idx = 0;
            while (true)
            {
                idx = haystack.IndexOf(needle, idx, StringComparison.Ordinal);
                if (idx < 0) return count;
                count++;
                idx += needle.Length;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
