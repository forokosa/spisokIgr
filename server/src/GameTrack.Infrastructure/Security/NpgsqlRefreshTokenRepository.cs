using GameTrack.Domain.Models;
using GameTrack.Domain.Repositories;
using GameTrack.Infrastructure.Persistence;
using Npgsql;

namespace GameTrack.Infrastructure.Security;

/// <summary>
/// Refresh-токены на чистом SQL. В БД хранится только SHA-256-хеш
/// (<c>char(64)</c>); сам непрозрачный токен остаётся в HttpOnly-cookie.
/// </summary>
public sealed class NpgsqlRefreshTokenRepository : IRefreshTokenRepository
{
    private const string InsertSql =
        """
        INSERT INTO refresh_tokens (account_id, token_hash, created_at, expires_at)
        VALUES (@account_id, @token_hash, now(), @expires_at)
        """;

    private const string SelectByHashSql =
        """
        SELECT t.token_hash, t.expires_at, t.revoked_at,
               a.id, a.login, a.email, a.role, a.created_at,
               COALESCE(p.display_name, a.login) AS display_name
        FROM refresh_tokens t
        JOIN accounts a ON a.id = t.account_id
        LEFT JOIN user_profiles p ON p.account_id = a.id
        WHERE t.token_hash = @token_hash
        """;

    private const string RevokeSql =
        """
        UPDATE refresh_tokens
        SET revoked_at = now(), replaced_by_hash = @replaced_by_hash
        WHERE token_hash = @token_hash AND revoked_at IS NULL
        """;

    private const string RevokeAllSql =
        """
        UPDATE refresh_tokens
        SET revoked_at = now()
        WHERE account_id = @account_id AND revoked_at IS NULL
        """;

    private const string DeleteExpiredSql =
        """
        DELETE FROM refresh_tokens
        WHERE expires_at < now() - interval '1 day'
        """;

    private readonly NpgsqlDataSource _dataSource;

    public NpgsqlRefreshTokenRepository(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    public async Task AddAsync(
        long accountStorageId,
        RefreshTokenGrant grant,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(grant);

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(InsertSql, connection);
        command.Parameters.AddWithValue("account_id", accountStorageId);
        command.Parameters.AddWithValue("token_hash", grant.Hash);
        command.Parameters.AddWithValue("expires_at", grant.ExpiresAt.UtcDateTime);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<RefreshTokenState?> FindByHashAsync(
        string tokenHash,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenHash);

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(SelectByHashSql, connection);
        command.Parameters.AddWithValue("token_hash", tokenHash);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var storageId = reader.GetInt64(reader.GetOrdinal("id"));
        var login = reader.GetString(reader.GetOrdinal("login"));
        var email = reader.GetString(reader.GetOrdinal("email"));
        var role = Domain.Enums.UserRoleExtensions.Parse(reader.GetString(reader.GetOrdinal("role")));
        var createdAt = reader.GetFieldValue<DateTime>(reader.GetOrdinal("created_at"));
        var displayName = reader.GetString(reader.GetOrdinal("display_name"));

        var account = new UserAccount(
            AccountIdMap.ToPublicId(login),
            displayName,
            email,
            login,
            role)
        {
            StorageId = storageId,
            CreatedAt = createdAt
        };

        var hash = reader.GetString(reader.GetOrdinal("token_hash")).Trim();
        var expiresAt = reader.GetFieldValue<DateTime>(reader.GetOrdinal("expires_at"));
        var revokedAt = reader.IsDBNull(reader.GetOrdinal("revoked_at"))
            ? (DateTime?)null
            : reader.GetFieldValue<DateTime>(reader.GetOrdinal("revoked_at"));

        return new RefreshTokenState(
            account,
            hash,
            new DateTimeOffset(DateTime.SpecifyKind(expiresAt, DateTimeKind.Utc)),
            revokedAt is null
                ? null
                : new DateTimeOffset(DateTime.SpecifyKind(revokedAt.Value, DateTimeKind.Utc)));
    }

    public async Task<bool> TryRevokeAsync(
        string tokenHash,
        string? replacedByHash,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenHash);

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(RevokeSql, connection);
        command.Parameters.AddWithValue("token_hash", tokenHash);
        command.Parameters.AddWithValue(
            "replaced_by_hash",
            replacedByHash is null ? DBNull.Value : replacedByHash);

        var affected = await command.ExecuteNonQueryAsync(cancellationToken);
        return affected == 1;
    }

    public async Task RevokeAllForAccountAsync(
        long accountStorageId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(RevokeAllSql, connection);
        command.Parameters.AddWithValue("account_id", accountStorageId);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteExpiredAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(DeleteExpiredSql, connection);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
