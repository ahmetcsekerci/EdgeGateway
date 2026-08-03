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
    public bool ShouldProcess(in TagValue current, in TagValue? previous)
    {
        // İlk değer (önceki değer yok) her zaman işlenir.
        if (!previous.HasValue)
        {
            return true;
        }

        return Math.Abs(current.Value - previous.Value.Value) > Deadband;
    }
}
