namespace EdgeGateway.Core.Models;

/// <summary>
/// Yedekleme hedefine yapılan gönderimin sonucunu taşır.
/// </summary>
public class SyncResult
{
    /// <summary>Gönderimin başarılı olup olmadığı.</summary>
    public bool Success { get; }

    /// <summary>Başarısızlık durumunda açıklayıcı hata mesajı (başarılıysa boş).</summary>
    public string? ErrorMessage { get; }

    /// <summary>Yapıcı: sonucu başarı/hata mesajı ile kurar.</summary>
    public SyncResult(bool success, string? errorMessage = null)
    {
        Success = success;
        ErrorMessage = errorMessage;
    }

    /// <summary>Başarılı bir sonuç üretir.</summary>
    public static SyncResult Ok() => new(true);

    /// <summary>Hata mesajıyla başarısız bir sonuç üretir.</summary>
    public static SyncResult Fail(string errorMessage) => new(false, errorMessage);
}
