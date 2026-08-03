using System.IO;
using EdgeGateway.Core.Abstractions;

namespace EdgeGateway.Infrastructure.Retention;

/// <summary>
/// Belirtilen disk yolunun doluluk yüzdesini döndüren servis.
/// Yol veya dosya sistemi sorgulanamazsa 0 döner (temizleme tetiklenmez).
/// </summary>
public sealed class DiskMonitor : IDiskMonitor
{
    /// <inheritdoc />
    public Task<double> GetUsagePercentageAsync(string path, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(GetUsagePercentage(path));
    }

    private static double GetUsagePercentage(string path)
    {
        // Yol mevcut değilse (örn. dizin henüz oluşturulmadıysa) 0 dön.
        if (!Directory.Exists(path))
        {
            return 0;
        }

        try
        {
            var drive = new DriveInfo(path);
            if (!drive.IsReady || drive.TotalSize <= 0)
            {
                return 0;
            }

            var totalBytes = drive.TotalSize;
            var freeBytes = drive.TotalFreeSpace;
            var usedBytes = totalBytes - freeBytes;

            return Math.Round(usedBytes * 100.0 / totalBytes, 2);
        }
        catch
        {
            return 0;
        }
    }
}
