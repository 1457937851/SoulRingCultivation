using System.Collections.Concurrent;
using System.Threading.Tasks;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 封板微修回归：WuhunData.EnsureLoaded 线程安全。
    // 旧实现先置 s_loaded=true 再 Clear()→AddRange()，并行窗口内另一线程 ById 读到空表→def==null，
    // 调用方（如 SoulModels.ResolveSoulName）回落到原始 ID（"B01" 而非「疾风狼」），复跑即绿，属测试并行竞态。
    public sealed class WuhunDataThreadSafetyTests
    {
        // Core 测试程序集不包含 src/WuhunData.cs 的 partial 实现，LoadFromHostCsv 被编译器剥离，
        // 因此 ById 恒走 Embedded 内嵌表：W01="剑"、B01="疾风狼"，断言值稳定、无环境依赖。
        [Fact]
        public void ById_UnderParallelLoad_AlwaysReturnsExpectedNames()
        {
            var bad = new ConcurrentBag<string>();
            Parallel.For(0, 4000, i =>
            {
                var b01 = WuhunData.ById("B01");
                if (b01 == null || b01.Name != "疾风狼")
                    bad.Add($"iter={i} B01 => {(b01 == null ? "<null>" : b01.Name)}");

                var w01 = WuhunData.ById("W01");
                if (w01 == null || w01.Name != "剑")
                    bad.Add($"iter={i} W01 => {(w01 == null ? "<null>" : w01.Name)}");
            });

            Assert.Empty(bad);
        }
    }
}
