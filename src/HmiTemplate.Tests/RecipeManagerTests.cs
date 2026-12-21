using System.IO;
using FluentAssertions;
using HmiTemplate.Core.Models;
using HmiTemplate.Core.Services;
using Xunit;

namespace HmiTemplate.Tests;

/// <summary>
/// 配方寫入：範圍檢查、一次 FC16 寫入、未連線要回報失敗
/// </summary>
public class RecipeManagerTests
{
    /// <summary>記錄寫入呼叫、不碰網路的 Master</summary>
    private sealed class RecordingMaster : ModbusMasterService
    {
        public List<(ushort Start, ushort[] Values)> Writes { get; } = [];

        public override Task WriteHoldingRegistersAsync(ushort startAddress, ushort[] values)
        {
            Writes.Add((startAddress, values));
            return Task.CompletedTask;
        }
    }

    private static RecipeModel Recipe(double temp, double speed, double pressure) => new()
    {
        Name = "T",
        TemperatureSetpoint = temp,
        SpeedSetpoint = speed,
        PressureLimit = pressure
    };

    private static string TempRecipesPath() =>
        Path.Combine(Path.GetTempPath(), $"hmi-recipes-{Guid.NewGuid():N}.json");

    [Fact]
    public async Task ApplyRecipe_WritesAllThreeRegistersInOneCall()
    {
        var master = new RecordingMaster();
        var manager = new RecipeManager(master, TempRecipesPath());

        await manager.ApplyRecipeAsync(Recipe(60.5, 1500, 150));

        master.Writes.Should().ContainSingle();
        master.Writes[0].Start.Should().Be(4);
        master.Writes[0].Values.Should().Equal(605, 1500, 1500);
    }

    [Theory]
    [InlineData(60, 1500, 7000, "壓力上限")]   // 70000 → 舊版會繞回寫成 4464
    [InlineData(60, 70000, 150, "轉速設定值")]  // 70000 → 舊版會繞回寫成 4464
    [InlineData(3276.8, 1500, 150, "溫度設定值")]  // 有號 INT 上限 3276.7
    [InlineData(-3276.9, 1500, 150, "溫度設定值")]
    [InlineData(60, -1, 150, "轉速設定值")]       // 轉速是無號，不能負
    public async Task ApplyRecipe_OutOfRange_RejectsWithoutWriting(
        double temp, double speed, double pressure, string field)
    {
        var master = new RecordingMaster();
        var manager = new RecipeManager(master, TempRecipesPath());

        var act = () => manager.ApplyRecipeAsync(Recipe(temp, speed, pressure));

        (await act.Should().ThrowAsync<ArgumentOutOfRangeException>())
            .Which.Message.Should().Contain(field).And.Contain("超出範圍").And.NotContain("Parameter");
        master.Writes.Should().BeEmpty("任一值超出範圍就整筆不寫");
    }

    [Fact]
    public void ToRegisters_AcceptsBoundaryValues()
    {
        RecipeManager.ToRegisters(Recipe(3276.7, 65535, 0)).Should().Equal(32767, 65535, 0);
    }

    [Fact]
    public void ToRegisters_NegativeTemperature_RoundTripsThroughDecode()
    {
        // -5.0°C → 有號 INT -50 → 線上是 65486；讀回要還原成 -5.0，不是 6548.6
        var regs = RecipeManager.ToRegisters(Recipe(-5, 1500, -12.5));
        regs.Should().Equal(65486, 1500, 65411);

        var data = ModbusMasterService.Decode([65486, 65411, 0, 0, regs[0], regs[1], regs[2]], [false, false, false, false]);
        data.Temperature.Should().Be(-5.0);
        data.Pressure.Should().Be(-12.5);
        data.TemperatureSetpoint.Should().Be(-5.0);
        data.PressureLimit.Should().Be(-12.5);
        data.SpeedSetpoint.Should().Be(1500);
    }

    [Fact]
    public async Task DefaultRecipes_AllFitTheRegisters()
    {
        // 出貨的 4 個預設配方，HR4/HR6 要在有號上限 3276.7 以內，套用時不會被拒絕
        var manager = new RecipeManager(new RecordingMaster(), TempRecipesPath());   // 檔案不存在 → 載入預設
        await manager.LoadAsync();

        manager.Recipes.Should().HaveCount(4);
        foreach (var r in manager.Recipes)
            FluentActions.Invoking(() => RecipeManager.ToRegisters(r)).Should().NotThrow(r.Name);
    }

    [Fact]
    public async Task ApplyRecipe_WhenDisconnected_Throws()
    {
        // 從未連線的真實 Master：寫入必須失敗，不能默默略過讓畫面顯示「已套用」
        var manager = new RecipeManager(new ModbusMasterService(), TempRecipesPath());

        var act = () => manager.ApplyRecipeAsync(Recipe(60, 1500, 150));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*未連線*");
    }
}
