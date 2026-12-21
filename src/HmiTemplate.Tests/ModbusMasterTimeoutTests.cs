using FluentAssertions;
using HmiTemplate.Core.Services;
using Xunit;

namespace HmiTemplate.Tests;

/// <summary>連到不存在的 IP：3 秒內要報錯，而且輪詢迴圈要繼續重試（不能因逾時就結束）</summary>
public class ModbusMasterTimeoutTests
{
    [Fact]
    public async Task UnreachableHost_ReportsErrorQuickly_AndKeepsRetrying()
    {
        var master = new ModbusMasterService();
        var statuses = new List<ConnectionStatus>();
        var retried = new TaskCompletionSource();
        master.StatusChanged += s =>
        {
            lock (statuses)
            {
                statuses.Add(s);
                if (statuses.Count(x => x == ConnectionStatus.Connecting) >= 2) retried.TrySetResult();
            }
        };

        var sw = System.Diagnostics.Stopwatch.StartNew();
        await master.StartAsync("192.0.2.1", 502);   // TEST-NET-1：文件保留位址，不會有設備回應
        try
        {
            // 第一次失敗（≤ 3 秒逾時）＋ 5 秒退避後再試一次
            (await Task.WhenAny(retried.Task, Task.Delay(12000))).Should().Be(retried.Task);
            sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
            lock (statuses) statuses.Should().Contain(ConnectionStatus.Error);
        }
        finally
        {
            await master.StopAsync();
        }
    }
}
