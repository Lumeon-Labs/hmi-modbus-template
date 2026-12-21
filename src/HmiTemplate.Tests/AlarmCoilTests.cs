using FluentAssertions;
using HmiTemplate.Core.Data;
using HmiTemplate.Core.Models;
using HmiTemplate.Core.Services;
using Xunit;

namespace HmiTemplate.Tests;

/// <summary>警報 Coil：只在值改變時寫；沒設定位址就完全不寫</summary>
public class AlarmCoilTests
{
    private sealed class RecordingMaster : ModbusMasterService
    {
        public List<(ushort Address, bool Value)> Writes { get; } = [];
        public override void WriteCoil(ushort address, bool value) => Writes.Add((address, value));
    }

    private static AlarmEngine Engine(RecordingMaster master, ushort? coil) => new(
        [new AlarmRule { Id = "ALM-001", Register = "HR0", Threshold = 800, Hysteresis = 780 }],
        new AlarmHistory(), master, coil);

    private static ProcessData Temp(double c) => new() { Temperature = c, Timestamp = DateTime.Now };

    [Fact]
    public void WritesOnlyWhenValueChanges()
    {
        var master = new RecordingMaster();
        var engine = Engine(master, 1);

        engine.Update(Temp(25));   // 第一次：寫一次 false
        engine.Update(Temp(25));
        engine.Update(Temp(90));   // 觸發：寫 true
        engine.Update(Temp(91));
        engine.Update(Temp(70));   // 清除：寫 false
        engine.Update(Temp(70));

        master.Writes.Should().Equal((1, false), (1, true), (1, false));
    }

    [Fact]
    public void NoAddress_NeverWrites()
    {
        // 接真 PLC 且沒設 alarmCoilAddress：不能碰 PLC 的任何 Coil
        var master = new RecordingMaster();
        var engine = Engine(master, null);

        engine.Update(Temp(25));
        engine.Update(Temp(90));
        engine.Update(Temp(70));

        master.Writes.Should().BeEmpty();
    }

    [Fact]
    public void UsesConfiguredAddress()
    {
        var master = new RecordingMaster();
        Engine(master, 17).Update(Temp(90));

        master.Writes.Should().Equal((17, true));
    }
}
