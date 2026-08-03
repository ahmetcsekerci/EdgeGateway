namespace EdgeGateway.Core.Models;

/// <summary>
/// Bir etiket değerinin veri kalitesini gösteren numaralandırma.
/// </summary>
public enum Quality
{
    /// <summary>Veri geçerli ve güvenilir.</summary>
    Good = 0,

    /// <summary>Veri geçerli ancak güvenilirlik şüpheli.</summary>
    Uncertain = 1,

    /// <summary>Veri geçersiz veya hatalı.</summary>
    Bad = 2,
}
