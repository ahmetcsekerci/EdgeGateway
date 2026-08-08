namespace EdgeGateway.Core.Models;

/// <summary>
/// Kullanıcıya yönelik uygulama-içi bildirim. Üst çubuktaki zil simgesinde
/// okunmamış sayacı olarak gösterilir.
/// </summary>
public sealed class Notification
{
    public string Id { get; set; } = string.Empty;

    /// <summary>Hedef kullanıcı adı.</summary>
    public string UserId { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;

    /// <summary>approval | assignment | alarm | info.</summary>
    public string Type { get; set; } = "info";

    public bool IsAcknowledged { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Bildirim tipi sabitleri.</summary>
public static class NotificationTypes
{
    public const string Approval = "approval";
    public const string Assignment = "assignment";
    public const string Alarm = "alarm";
    public const string Info = "info";
}
