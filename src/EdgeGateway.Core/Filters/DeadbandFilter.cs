using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Filters;

/// <summary>
/// Mevcut ve önceki etiket değeri arasındaki mutlak farkı bir eşik (deadband)
/// değeriyle karşılaştırarak verinin işlenip işlenmeyeceğine karar veren filtre.
/// </summary>
public sealed class DeadbandFilter : ITagFilter
{
    /// <summary>Ölü bant (deadband) eşiği. Mutlak fark bu değeri aşarsa değer işlenir.</summary>
    public double Deadband { get; set; }

    /// <summary>
    /// Yapıcı: deadband eşiğini ayarlar.
    /// </summary>
    /// <param name="deadband">Mutlak fark bu değeri aşarsa değer işlenir. Negatif olamaz.</param>
    public DeadbandFilter(double deadband)
    {
        if (deadband < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(deadband), "Deadband değeri negatif olamaz.");
        }

        Deadband = deadband;
    }

    /// <inheritdoc />
    public bool ShouldProcess(in TagValue current, in TagValue? previous) =>
        Passes(in current, in previous, Deadband);

    /// <summary>
    /// Ölü bant kararının saf (durumsuz) çekirdeği: ilk değer her zaman geçer;
    /// aksi hâlde mutlak fark <paramref name="deadband"/> eşiğini aşmalıdır.
    /// Hem genel (singleton) filtre hem de <c>IngestionWorker</c>'daki etiket-başına
    /// deadband yolu bu ortak mantığı kullanır.
    /// </summary>
    public static bool Passes(in TagValue current, in TagValue? previous, double deadband)
    {
        // İlk değer (önceki değer yok) her zaman işlenir.
        if (!previous.HasValue)
        {
            return true;
        }

        return Math.Abs(current.Value - previous.Value.Value) > Math.Abs(deadband);
    }
}
