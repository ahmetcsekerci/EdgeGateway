namespace EdgeGateway.Core.Models;

/// <summary>
/// İş emri zaman çizelgesi denetim kaydı. Her eylem (oluşturma, atama, durum
/// değişikliği, onay/ret) kronolojik bir giriş üretir.
/// </summary>
public sealed class WorkOrderHistory
{
    public string Id { get; set; } = string.Empty;
    public string WorkOrderId { get; set; } = string.Empty;

    /// <summary>Eylemi yapan kullanıcı (kullanıcı adı) veya "system".</summary>
    public string ActorUserId { get; set; } = "system";

    /// <summary>Eylemi yapanın görünen adı.</summary>
    public string ActorName { get; set; } = string.Empty;

    /// <summary>CREATED | ASSIGNED | STATUS_CHANGE | STATUS_CHANGE_REQUESTED | APPROVED | REJECTED.</summary>
    public string Action { get; set; } = string.Empty;

    public string? FromStatus { get; set; }
    public string? ToStatus { get; set; }
    public string? Comments { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
