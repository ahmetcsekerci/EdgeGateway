using Dapper;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// <c>Tags</c> tablosu üzerinde etiket tanımlarını okuyup yazan depo.
/// </summary>
public sealed class SqliteTagRepository : ITagRepository
{
    private const string SelectColumns = "Id, TagId, Name, Description, Unit, Enabled, CreatedAt, UpdatedAt";

    private readonly ISqliteConnectionFactory _connectionFactory;

    public SqliteTagRepository(ISqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TagDefinition>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        var rows = await connection.QueryAsync<TagDefinition>(
            $"""
            SELECT {SelectColumns}
            FROM Tags
            ORDER BY TagId ASC;
            """);

        return rows.AsList();
    }

    /// <inheritdoc />
    public async Task<TagDefinition?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        return await connection.QuerySingleOrDefaultAsync<TagDefinition>(
            $"""
            SELECT {SelectColumns}
            FROM Tags
            WHERE Id = @Id;
            """,
            new { Id = id });
    }

    /// <inheritdoc />
    public async Task<TagDefinition?> GetByTagIdAsync(string tagId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        return await connection.QuerySingleOrDefaultAsync<TagDefinition>(
            $"""
            SELECT {SelectColumns}
            FROM Tags
            WHERE TagId = @TagId;
            """,
            new { TagId = tagId });
    }

    /// <inheritdoc />
    public async Task<long> AddAsync(TagDefinition tag, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        const string sql = """
            INSERT INTO Tags (TagId, Name, Description, Unit, Enabled, CreatedAt, UpdatedAt)
            VALUES (@TagId, @Name, @Description, @Unit, @Enabled, @CreatedAt, @UpdatedAt);
            SELECT last_insert_rowid();
            """;

        var now = DateTimeOffset.UtcNow;
        tag.CreatedAt = now;
        tag.UpdatedAt = now;

        return await connection.ExecuteScalarAsync<long>(sql, tag);
    }

    /// <inheritdoc />
    public async Task<bool> UpdateAsync(TagDefinition tag, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        tag.UpdatedAt = DateTimeOffset.UtcNow;

        var affected = await connection.ExecuteAsync(
            """
            UPDATE Tags
            SET TagId = @TagId,
                Name = @Name,
                Description = @Description,
                Unit = @Unit,
                Enabled = @Enabled,
                UpdatedAt = @UpdatedAt
            WHERE Id = @Id;
            """,
            tag);

        return affected > 0;
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        var affected = await connection.ExecuteAsync(
            "DELETE FROM Tags WHERE Id = @Id;",
            new { Id = id });

        return affected > 0;
    }

    /// <inheritdoc />
    public async Task<int> BulkUpsertAsync(IReadOnlyList<TagDefinition> tags, CancellationToken cancellationToken = default)
    {
        if (tags.Count == 0)
        {
            return 0;
        }

        using var connection = _connectionFactory.CreateConnection();
        using var transaction = connection.BeginTransaction();

        var now = DateTimeOffset.UtcNow;
        var count = 0;

        try
        {
            const string sql = """
                INSERT INTO Tags (TagId, Name, Description, Unit, Enabled, CreatedAt, UpdatedAt)
                VALUES (@TagId, @Name, @Description, @Unit, @Enabled, @CreatedAt, @UpdatedAt)
                ON CONFLICT(TagId) DO UPDATE SET
                    Name = excluded.Name,
                    Description = excluded.Description,
                    Unit = excluded.Unit,
                    Enabled = excluded.Enabled,
                    UpdatedAt = excluded.UpdatedAt;
                """;

            foreach (var tag in tags)
            {
                cancellationToken.ThrowIfCancellationRequested();

                tag.CreatedAt = now;
                tag.UpdatedAt = now;
                count += await connection.ExecuteAsync(sql, tag, transaction);
            }

            transaction.Commit();
            return count;
        }
        catch
        {
            try
            {
                transaction.Rollback();
            }
            catch
            {
                // İkincil hata; asıl hatayı yutmayız.
            }

            throw;
        }
    }
}
