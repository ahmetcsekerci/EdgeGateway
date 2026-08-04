using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Scada;

/// <summary>
/// Largest-Triangle-Three-Buckets (LTTB) altörnekleme.
///
/// Sabit aralıklı örneklemenin aksine LTTB, görsel olarak anlamlı noktaları
/// (tepe/dip/kırılma) korur; bu yüzden trend grafiklerinde tercih edilir.
/// Referans: Sveinn Steinarsson, "Downsampling Time Series for Visual
/// Representation" (2013).
///
/// Karmaşıklık O(n), bellek O(threshold).
/// </summary>
public static class Lttb
{
    /// <summary>
    /// <paramref name="data"/> serisini en fazla <paramref name="threshold"/>
    /// noktaya indirger. Zaten daha kısaysa olduğu gibi döndürür.
    /// </summary>
    public static List<DataPoint> Downsample(IReadOnlyList<DataPoint> data, int threshold)
    {
        var count = data.Count;

        // İlk ve son nokta her zaman korunur; 3'ten küçük eşik anlamsızdır.
        if (threshold >= count || threshold < 3)
        {
            return data.ToList();
        }

        var sampled = new List<DataPoint>(threshold) { data[0] };

        // Kova genişliği (ilk ve son nokta hariç).
        var every = (double)(count - 2) / (threshold - 2);
        var a = 0; // Seçili önceki noktanın indeksi

        for (var i = 0; i < threshold - 2; i++)
        {
            // --- Sonraki kovanın ortalaması (üçgenin üçüncü köşesi) ---
            var avgRangeStart = (int)Math.Floor((i + 1) * every) + 1;
            var avgRangeEnd = (int)Math.Floor((i + 2) * every) + 1;
            if (avgRangeEnd > count) avgRangeEnd = count;

            double avgX = 0, avgY = 0;
            var avgCount = avgRangeEnd - avgRangeStart;
            if (avgCount <= 0)
            {
                avgRangeStart = Math.Min(avgRangeStart, count - 1);
                avgRangeEnd = Math.Min(avgRangeStart + 1, count);
                avgCount = Math.Max(1, avgRangeEnd - avgRangeStart);
            }

            for (var j = avgRangeStart; j < avgRangeEnd; j++)
            {
                avgX += data[j].Timestamp.ToUnixTimeMilliseconds();
                avgY += data[j].Value;
            }
            avgX /= avgCount;
            avgY /= avgCount;

            // --- Bu kovadaki adaylar ---
            var rangeOffs = (int)Math.Floor(i * every) + 1;
            var rangeTo = (int)Math.Floor((i + 1) * every) + 1;
            if (rangeTo > count) rangeTo = count;

            var pointAx = (double)data[a].Timestamp.ToUnixTimeMilliseconds();
            var pointAy = data[a].Value;

            var maxArea = -1.0;
            var maxAreaIndex = rangeOffs;

            for (var j = rangeOffs; j < rangeTo; j++)
            {
                // Üçgen alanı (2× — sabit çarpan karşılaştırmayı etkilemez).
                var area = Math.Abs(
                    (pointAx - avgX) * (data[j].Value - pointAy) -
                    (pointAx - data[j].Timestamp.ToUnixTimeMilliseconds()) * (avgY - pointAy)) * 0.5;

                if (area > maxArea)
                {
                    maxArea = area;
                    maxAreaIndex = j;
                }
            }

            if (maxAreaIndex >= 0 && maxAreaIndex < count)
            {
                sampled.Add(data[maxAreaIndex]);
                a = maxAreaIndex;
            }
        }

        sampled.Add(data[count - 1]);
        return sampled;
    }
}
