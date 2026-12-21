using HmiTemplate.Core.Data;
using HmiTemplate.Core.Services;
using HmiTemplate.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using System.Windows;

namespace HmiTemplate.UI;

/// <summary>
/// WPF 應用程式入口
/// 負責 DI 容器設定、服務啟動順序：
///   1. Slave 啟動 → 2. Simulator 啟動 → 3. 等 500ms → 4. Master 啟動 → 5. 顯示視窗
///   （config.json 的 UseBuiltInSimulator=false 時跳過 1～3，直接連真實 PLC）
/// </summary>
public partial class App : Application
{
    private ServiceProvider? _serviceProvider;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 設定 Serilog 日誌（寫入 exe 旁的 logs/hmi-.log，每天一個檔案）。
        // 用 BaseDirectory 而不是相對路徑：從捷徑或其他資料夾啟動時 log 才不會跑到別處
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.File(
                path: System.IO.Path.Combine(AppContext.BaseDirectory, "logs", "hmi-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7)
            .CreateLogger();

        Log.Information("HMI Template 啟動中...");

        // 建立 DI 容器
        var services = new ServiceCollection();
        RegisterServices(services);
        _serviceProvider = services.BuildServiceProvider();

        // 在背景啟動服務，不阻塞 UI 執行緒
        _ = Task.Run(StartServicesAsync);
    }

    /// <summary>
    /// 依序啟動所有後台服務並顯示主視窗
    /// </summary>
    private async Task StartServicesAsync()
    {
        try
        {
            var sp = _serviceProvider!;
            var slave = sp.GetRequiredService<ModbusSlaveService>();
            var simulator = sp.GetRequiredService<DataSimulatorService>();
            var master = sp.GetRequiredService<ModbusMasterService>();
            var configStore = sp.GetRequiredService<ConfigStore>();
            var recipeManager = sp.GetRequiredService<RecipeManager>();

            // 載入設定
            await configStore.LoadAsync();
            await recipeManager.LoadAsync();

            var conn = configStore.Config.Connection;
            master.SlaveId = conn.SlaveId;
            slave.SlaveId = conn.SlaveId;
            if (conn.UseBuiltInSimulator)
            {
                // Step 1：啟動 Slave（讓 TCP Listener 就緒）。Port 被別的程式佔住時
                // 只警告、不退出：Master 照樣去連 Host:Port（可能正是使用者開的 Modbus 模擬軟體）
                try
                {
                    await slave.StartAsync(conn.Port);
                    Log.Information("Modbus Slave 就緒");

                    // Step 2：啟動數據模擬器（開始更新 Slave 暫存器）
                    await simulator.StartAsync();
                    Log.Information("DataSimulator 就緒");

                    // Step 3：等待 500ms 確保 Slave 完全就緒
                    await Task.Delay(500);
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "內建 Slave 啟動失敗，改為只用 Master 連線 {Host}:{Port}", conn.Host, conn.Port);
                    _ = Dispatcher.BeginInvoke(() => MessageBox.Show(
                        $"內建模擬器無法啟動：{ex.Message}\n\nPort {conn.Port} 可能已被其他程式佔用。" +
                        $"程式會繼續執行，直接連線 {conn.Host}:{conn.Port}。",
                        "HMI Template - 內建模擬器未啟動",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning));
                }
            }
            else
            {
                Log.Information("UseBuiltInSimulator=false：不啟動內建 Slave／模擬器，直接連線 {Host}:{Port}",
                    conn.Host, conn.Port);
            }

            // Step 4：啟動 Master（連線到內建 Slave 或真實 PLC）
            await master.StartAsync(conn.Host, conn.Port);
            master.SetReadInterval(conn.ReadIntervalMs);
            Log.Information("Modbus Master 就緒");

            // Step 4b：把每一筆讀值餵給警報引擎。這裡才解析 AlarmEngine，
            // 確保它拿到的是 LoadAsync 之後的規則清單，而不是空的預設值
            var alarmEngine = sp.GetRequiredService<AlarmEngine>();
            master.DataReceived += alarmEngine.Update;
            Log.Information("AlarmEngine 已接上 Master 資料流（{Count} 條規則）",
                configStore.Config.AlarmRules.Count);

            // Step 5：在 UI 執行緒顯示主視窗
            await Dispatcher.InvokeAsync(() =>
            {
                var mainVm = sp.GetRequiredService<MainViewModel>();
                var mainWindow = new MainWindow { DataContext = mainVm };
                MainWindow = mainWindow;
                mainWindow.Show();
                Log.Information("主視窗顯示完成");
            });
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "服務啟動失敗");
            await Dispatcher.InvokeAsync(() =>
            {
                MessageBox.Show(
                    $"服務啟動失敗：{ex.Message}\n\n請確認 Port 502 未被佔用。",
                    "HMI Template - 啟動錯誤",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                Shutdown(1);
            });
        }
    }

    /// <summary>
    /// 注冊所有服務（全部 Singleton）
    /// </summary>
    private static void RegisterServices(IServiceCollection services)
    {
        // Core Services
        services.AddSingleton<ConfigStore>();
        services.AddSingleton<AlarmHistory>();
        services.AddSingleton<TrendBuffer>();
        services.AddSingleton<ModbusSlaveService>();
        services.AddSingleton<ModbusMasterService>();
        services.AddSingleton<DataSimulatorService>();

        // AlarmEngine 需要從 ConfigStore 取得規則，用工廠建立
        services.AddSingleton<AlarmEngine>(sp =>
        {
            var configStore = sp.GetRequiredService<ConfigStore>();
            var history = sp.GetRequiredService<AlarmHistory>();
            var master = sp.GetRequiredService<ModbusMasterService>();
            var conn = configStore.Config.Connection;
            // 模擬模式：警報寫內建 Slave 的 Coil1（儀表板警報燈讀它）；接真 PLC：只有設定 alarmCoilAddress 才寫
            ushort? alarmCoil = conn.UseBuiltInSimulator ? (ushort)1 : conn.AlarmCoilAddress;
            return new AlarmEngine(configStore.Config.AlarmRules, history, master, alarmCoil);
        });

        services.AddSingleton<RecipeManager>();

        // ViewModels
        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<TrendViewModel>();
        services.AddSingleton<RecipeViewModel>();
        services.AddSingleton<AlarmViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainViewModel>();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Information("HMI Template 關閉中...");

        // 停止所有服務
        if (_serviceProvider != null)
        {
            var master = _serviceProvider.GetService<ModbusMasterService>();
            var simulator = _serviceProvider.GetService<DataSimulatorService>();
            var slave = _serviceProvider.GetService<ModbusSlaveService>();

            // 不可在 UI 執行緒上直接 .GetResult() 等 StopAsync：它的 await 要回 UI 執行緒，
            // 兩邊互等就死結、行程不會結束、Port 502 一直被佔住。改丟到執行緒池並設上限
            var stopped = Task.Run(async () =>
            {
                if (master != null) await master.StopAsync();
                if (simulator != null) await simulator.StopAsync();
                if (slave != null) await slave.StopAsync();
            }).Wait(TimeSpan.FromSeconds(8));
            if (!stopped) Log.Warning("服務停止逾時，強制結束");

            _serviceProvider.Dispose();
        }

        Log.CloseAndFlush();
        base.OnExit(e);
    }
}
