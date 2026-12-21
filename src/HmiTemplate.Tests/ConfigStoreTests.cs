using System.IO;
using FluentAssertions;
using HmiTemplate.Core.Data;
using HmiTemplate.Core.Models;
using HmiTemplate.Core.Services;
using Xunit;

namespace HmiTemplate.Tests;

/// <summary>
/// 警報執行中狀態（IsTriggered）不可存進 config.json，否則重啟後警報永遠不再觸發
/// </summary>
public class ConfigStoreTests
{
    private static ProcessData Temp(double c) => new() { Temperature = c, Timestamp = DateTime.Now };

    [Fact]
    public async Task SaveWhileAlarmActive_ThenReload_AlarmStillFires()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hmi-config-{Guid.NewGuid():N}.json");
        try
        {
            // 第一次執行：警報觸發中時按「套用」存檔
            var store = new ConfigStore(path);
            await store.LoadAsync();
            var engine = new AlarmEngine(store.Config.AlarmRules, new AlarmHistory());
            engine.Update(Temp(90.0));
            store.Config.AlarmRules.Single(r => r.Id == "ALM-001").IsTriggered.Should().BeTrue();
            await store.SaveAsync();

            File.ReadAllText(path).Should().NotContain("IsTriggered");

            // 重啟：讀回設定，警報要能再次觸發
            var reloaded = new ConfigStore(path);
            await reloaded.LoadAsync();
            reloaded.Config.AlarmRules.Should().OnlyContain(r => !r.IsTriggered);

            var engine2 = new AlarmEngine(reloaded.Config.AlarmRules, new AlarmHistory());
            engine2.Update(Temp(90.0));
            engine2.ActiveAlarms.Should().ContainSingle(a => a.AlarmId == "ALM-001");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void StaleTriggeredState_WithoutRecord_RecoversAfterClearLevel()
    {
        // 模擬舊版 config.json 留下的 IsTriggered=true（沒有對應的警報記錄）
        var rule = new AlarmRule { Id = "ALM-001", Register = "HR0", Threshold = 800, Hysteresis = 780, IsTriggered = true };
        var engine = new AlarmEngine([rule], new AlarmHistory());

        engine.Update(Temp(70.0));   // 低於清除閾值 → 狀態要被重設
        rule.IsTriggered.Should().BeFalse();

        engine.Update(Temp(90.0));   // 再次超標 → 要觸發
        engine.ActiveAlarms.Should().ContainSingle();
    }
}

/// <summary>存檔失敗不能被吞掉，否則使用者不知道設定／配方沒存到</summary>
public class SaveFailureTests
{
    private static string UnwritablePath(string name) =>
        Path.Combine(Path.GetTempPath(), $"hmi-missing-{Guid.NewGuid():N}", name);   // 資料夾不存在

    [Fact]
    public async Task ConfigStore_SaveFailure_Throws()
    {
        var store = new ConfigStore(UnwritablePath("config.json"));
        await store.LoadAsync();

        await store.Invoking(s => s.SaveAsync()).Should().ThrowAsync<IOException>();
    }

    [Fact]
    public async Task RecipeManager_SaveFailure_Throws()
    {
        var manager = new RecipeManager(new ModbusMasterService(), UnwritablePath("recipes.json"));
        await manager.LoadAsync();

        await manager.Invoking(m => m.SaveAsync()).Should().ThrowAsync<IOException>();
    }
}

/// <summary>第一次執行要在 exe 旁產生 config.json，使用者才能照 README 去改</summary>
public class ConfigFirstRunTests
{
    [Fact]
    public async Task Load_WhenFileMissing_WritesDefaultsToDisk()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hmi-first-{Guid.NewGuid():N}.json");
        try
        {
            await new ConfigStore(path).LoadAsync();

            File.Exists(path).Should().BeTrue();
            var json = File.ReadAllText(path);
            json.Should().Contain("UseBuiltInSimulator").And.Contain("ALM-001");

            // 使用者改檔後重新啟動，改的值要生效（不會被預設值蓋回去）
            File.WriteAllText(path, json.Replace("\"UseBuiltInSimulator\": true", "\"UseBuiltInSimulator\": false"));
            var reloaded = new ConfigStore(path);
            await reloaded.LoadAsync();
            reloaded.Config.Connection.UseBuiltInSimulator.Should().BeFalse();
            reloaded.Config.AlarmRules.Should().HaveCount(3);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
