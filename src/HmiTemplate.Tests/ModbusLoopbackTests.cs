using System.IO;
using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using HmiTemplate.Core.Data;
using HmiTemplate.Core.Models;
using HmiTemplate.Core.Services;
using Xunit;

namespace HmiTemplate.Tests;

/// <summary>
/// 真的走 Modbus TCP：本機 Slave 當成「外部 PLC」，驗證配方與警報 Coil1 都經由 Master 寫進設備
/// </summary>
public class ModbusLoopbackTests : IAsyncLifetime
{
    private readonly ModbusSlaveService _plc = new();
    private readonly ModbusMasterService _master = new();

    public async Task InitializeAsync()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        await _plc.StartAsync(port);
        await _master.StartAsync("127.0.0.1", port);
        for (var i = 0; i < 50 && _master.Status != ConnectionStatus.Connected; i++)
            await Task.Delay(100);
        _master.Status.Should().Be(ConnectionStatus.Connected);
    }

    public async Task DisposeAsync()
    {
        await _master.StopAsync();
        await _plc.StopAsync();
    }

    [Fact]
    public async Task ApplyRecipe_WritesHr4ToHr6OnTheDevice()
    {
        var manager = new RecipeManager(_master, Path.Combine(Path.GetTempPath(), $"hmi-r-{Guid.NewGuid():N}.json"));

        await manager.ApplyRecipeAsync(new RecipeModel { Name = "T", TemperatureSetpoint = 72.5, SpeedSetpoint = 1800, PressureLimit = 135 });

        _plc.ReadHoldingRegister(4).Should().Be(725);
        _plc.ReadHoldingRegister(5).Should().Be(1800);
        _plc.ReadHoldingRegister(6).Should().Be(1350);
    }

    [Fact]
    public async Task ActiveAlarm_WritesCoil1OnTheDeviceThroughMaster()
    {
        var engine = new AlarmEngine(
            [new AlarmRule { Id = "ALM-001", Register = "HR0", Threshold = 800, Hysteresis = 780 }],
            new AlarmHistory(), _master);
        var sawAlarm = new TaskCompletionSource();
        _master.DataReceived += d => { if (d.HasAlarm) sawAlarm.TrySetResult(); };

        engine.Update(new ProcessData { Temperature = 90.0, Timestamp = DateTime.Now });

        // 下一輪輪詢從「設備」讀回 Coil1 = true
        (await Task.WhenAny(sawAlarm.Task, Task.Delay(5000))).Should().Be(sawAlarm.Task);
    }
}
