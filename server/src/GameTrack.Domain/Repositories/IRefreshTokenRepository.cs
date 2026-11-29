using GameTrack.Domain.Models;

namespace GameTrack.Domain.Repositories;

/// <summary>
/// Хранилище refresh-токенов. В БД попадает только SHA-256-хеш:
/// сам непрозрачный токен хранится в HttpOnly-cookie.
/// </summary>
public interface IRefreshTokenRepository
{
    Task AddAsync(
        long accountStorageId,
        RefreshTokenGrant grant,
        CancellationToken cancellationToken = default);

    /// <summary>Возвращает запись даже отозванную: это нужно для detection повторного использования.</summary>
    Task<RefreshTokenState?> FindByHashAsync(
        string tokenHash,
        CancellationToken cancellationToken = default);

    /// <summary>Атомарно отзывает активный токен. false — токен уже отозван или не найден.</summary>
    Task<bool> TryRevokeAsync(
        string tokenHash,
        string? replacedByHash,
        CancellationToken cancellationToken = default);

    Task RevokeAllForAccountAsync(
        long accountStorageId,
        CancellationToken cancellationToken = default);

    Task DeleteExpiredAsync(CancellationToken cancellationToken = default);
}
