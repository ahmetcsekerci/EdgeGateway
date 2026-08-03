using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

/// <summary>
/// Mevcut ve önceki <see cref="TagValue"/> değerine bakarak verinin
/// işlenip işlenmeyeceğine karar veren filtreleme sözleşmesi.
/// </summary>
public interface ITagFilter
{
    /// <summary>
    /// Bir etiket değerinin işlem hattına kabul edilip edilmeyeceğini belirler.
    /// </summary>
    /// <param name="current">İşlenmek üzere gelen mevcut değer.</param>
    /// <param name="previous">Aynı etiket için son bilinen değer (yoksa null).</param>
    /// <returns>Değer işlenmeli ise <c>true</c>.</returns>
    bool ShouldProcess(in TagValue current, in TagValue? previous);
}
