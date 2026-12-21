using FluentAssertions;
using HmiTemplate.Core.Data;
using Xunit;

namespace HmiTemplate.Tests;

/// <summary>趨勢緩衝區要保留 5 分鐘，不管讀取間隔是多少</summary>
public class TrendBufferTests
{
    [Theory]
    [InlineData(100)]
    [InlineData(500)]
    [InlineData(2000)]
    public void KeepsFiveMinutes_AtAnyReadInterval(int intervalMs)
    {
        var buffer = new TrendBuffer();
        var start = new DateTime(2026, 1, 1, 8, 0, 0);
        var last = start;
        for (var t = 0; t <= 10 * 60 * 1000; t += intervalMs)   // 餵 10 分鐘
        {
            last = start.AddMilliseconds(t);
            buffer.Add(new TrendPoint(last, 0, 0, 0, 0));
        }

        var points = buffer.GetAll();
        (last - points[0].Time).Should().Be(TimeSpan.FromMinutes(5));
        points.Should().HaveCount(5 * 60 * 1000 / intervalMs + 1);
    }
}
