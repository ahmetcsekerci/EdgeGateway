using System.Diagnostics;

namespace EdgeGateway.Host.Api;

/// <summary>
/// Barındıran .NET sürecinin canlı CPU/RAM/thread ölçümlerini üretir.
///
/// CPU yüzdesi tek bir anlık okumadan hesaplanamaz — iki örnek arasındaki
/// <see cref="Process.TotalProcessorTime"/> farkı, geçen duvar-saati süresine ve
/// çekirdek sayısına bölünerek bulunur. Bu sınıf son örneği saklar ve ardışık
/// <see cref="Sample"/> çağrılarında farkı alır. Singleton olarak kaydedilmelidir.
/// </summary>
public sealed class SystemDiagnosticsSampler
{
    private readonly object _lock = new();
    private DateTime _lastSampleUtc;
    private TimeSpan _lastCpuTime;
    private double _lastCpuPercent;

    public SystemDiagnosticsSampler()
    {
        var proc = Process.GetCurrentProcess();
        _lastSampleUtc = DateTime.UtcNow;
        _lastCpuTime = proc.TotalProcessorTime;
    }

    /// <summary>
    /// Anlık süreç ölçümlerini döndürür. CPU%, önceki örnekten bu yana geçen
    /// aralıkta hesaplanır; çok sık çağrılırsa (aralık &lt; 250 ms) son bilinen
    /// yüzde yeniden kullanılır (aksi halde bölme çok gürültülü olur).
    /// </summary>
    public SystemDiagnostics Sample()
    {
        var proc = Process.GetCurrentProcess();

        lock (_lock)
        {
            var nowUtc = DateTime.UtcNow;
            var nowCpu = proc.TotalProcessorTime;
            var wallMs = (nowUtc - _lastSampleUtc).TotalMilliseconds;

            if (wallMs >= 250)
            {
                var cpuMs = (nowCpu - _lastCpuTime).TotalMilliseconds;
                var cores = Math.Max(1, Environment.ProcessorCount);
                var pct = cpuMs / (wallMs * cores) * 100.0;
                _lastCpuPercent = Math.Clamp(pct, 0, 100);
                _lastSampleUtc = nowUtc;
                _lastCpuTime = nowCpu;
            }

            return new SystemDiagnostics
            {
                CpuUsagePercent = Math.Round(_lastCpuPercent, 1),
                WorkingSetBytes = proc.WorkingSet64,
                ManagedMemoryBytes = GC.GetTotalMemory(forceFullCollection: false),
                ThreadCount = proc.Threads.Count,
                Gen2Collections = GC.CollectionCount(2),
            };
        }
    }
}

/// <summary>Tek bir süreç sağlığı ölçüm anı.</summary>
public sealed class SystemDiagnostics
{
    public double CpuUsagePercent { get; set; }
    public long WorkingSetBytes { get; set; }
    public long ManagedMemoryBytes { get; set; }
    public int ThreadCount { get; set; }
    public int Gen2Collections { get; set; }
}

/// <summary>
/// Canlı SignalR bağlantı sayacı. <see cref="EdgeHub"/> her bağlan/kopmada
/// günceller; durum uç noktası anlık bağlı istemci sayısını okur. Singleton.
/// </summary>
public sealed class HubConnectionCounter
{
    private int _count;

    /// <summary>Şu anda bağlı istemci sayısı.</summary>
    public int Current => Volatile.Read(ref _count);

    public void Increment() => Interlocked.Increment(ref _count);

    public void Decrement()
    {
        // Negatife düşmeyi önle (çift-kopma gibi uç durumlar).
        if (Interlocked.Decrement(ref _count) < 0)
        {
            Interlocked.Exchange(ref _count, 0);
        }
    }
}
