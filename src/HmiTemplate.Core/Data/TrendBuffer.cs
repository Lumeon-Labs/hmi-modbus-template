namespace HmiTemplate.Core.Data;

/// <summary>
/// 單筆趨勢資料點，記錄各製程變數的瞬間值
/// </summary>
/// <param name="Time">資料時間戳記</param>
/// <param name="Temperature">溫度（°C）</param>
/// <param name="Pressure">壓力（kPa）</param>
/// <param name="Speed">轉速（RPM）</param>
/// <param name="Flow">流量（L/min）</param>
public record TrendPoint(
    DateTime Time,
    double Temperature,
    double Pressure,
    double Speed,
    double Flow);

/// <summary>
/// 趨勢緩衝區，保留最近 5 分鐘的樣本（依時間裁切，不管讀取間隔是 100 ms 還是 2000 ms）
/// 執行緒安全（lock）
/// </summary>
public class TrendBuffer
{
    /// <summary>保留的時間長度</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    private readonly Queue<TrendPoint> _buffer = new();
    private readonly object _lock = new();

    /// <summary>加入新資料點，並移除比它早 5 分鐘以上的舊點</summary>
    public void Add(TrendPoint point)
    {
        lock (_lock)
        {
            _buffer.Enqueue(point);
            var cutoff = point.Time - Window;
            while (_buffer.Peek().Time < cutoff)
                _buffer.Dequeue();
        }
    }

    /// <summary>取得所有資料</summary>
    public IReadOnlyList<TrendPoint> GetAll()
    {
        lock (_lock)
        {
            return _buffer.ToArray();
        }
    }

    /// <summary>清除緩衝區</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _buffer.Clear();
        }
    }
}
