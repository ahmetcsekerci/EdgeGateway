using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

/// <summary>
/// Etiket (tag) tanımlarının <c>Tags</c> tablosu üzerinde okunup yazıldığı depo sözleşmesi.
/// Frontend'in tag yönetimi (CRUD, keşif, içe aktarım) bu sözleşme üzerinden çalışır.
/// </summary>
public interface ITagRepository
{
    /// <summary>Tüm etiket tanımlarını getirir.</summary>
    Task<IReadOnlyList<TagDefinition>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>Belirtilen kimliğe sahip etiket tanımını getirir (yoksa null).</summary>
    Task<TagDefinition?> GetByIdAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>Belirtilen TagId'ye sahip etiket tanımını getirir (yoksa null).</summary>
    Task<TagDefinition?> GetByTagIdAsync(string tagId, CancellationToken cancellationToken = default);

    /// <summary>Yeni bir etiket tanımı ekler ve üretilen kimliği geri döner.</summary>
    Task<long> AddAsync(TagDefinition tag, CancellationToken cancellationToken = default);

    /// <summary>Mevcut bir etiket tanımını günceller; satır etkilenmediyse false döner.</summary>
    Task<bool> UpdateAsync(TagDefinition tag, CancellationToken cancellationToken = default);

    /// <summary>Belirtilen kimliğe sahip etiket tanımını siler; satır etkilenmediyse false döner.</summary>
    Task<bool> DeleteAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Birden fazla etiket tanımını tek transaction içinde ekler (içe aktarım için).
    /// TagId çakışması durumunda mevcut kayıt güncellenir (upsert).
    /// </summary>
    Task<int> BulkUpsertAsync(IReadOnlyList<TagDefinition> tags, CancellationToken cancellationToken = default);
}
