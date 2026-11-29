using GameTrack.Domain.Models;
using GameTrack.Domain.Repositories;

namespace GameTrack.Tests.Fakes;

/// <summary>In-memory refresh-токены для unit-тестов.</summary>
public sealed class FakeRefreshTokenRepository : IRefreshTokenRepository
{
    private readonly object _sync = new();
    private readonly Dictionary<string, RefreshTokenState> _tokens = new(StringComparer.Ordinal);
    private readonly Func<long, UserAccount?>? _resolveAccount;

    public FakeRefreshTokenRepository(Func<long, UserAccount?>? resolveAccount = null)
    {
        _resolveAccount = resolveAccount;
    }

    public async Task AddAsync(
        long accountStorageId,
        RefreshTokenGrant grant,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(grant);

        await Task.CompletedTask;
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            _tokens[grant.Hash] = new RefreshTokenState(
                new UserAccount(Guid.Empty, string.Empty, string.Empty)
                {
                    StorageId = accountStorageId
                },
                grant.Hash,
                grant.ExpiresAt,
                RevokedAt: null);
        }
    }

    public Task<RefreshTokenState?> FindByHashAsync(
        string tokenHash,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenHash);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            if (!_tokens.TryGetValue(tokenHash, out var state))
            {
                return Task.FromResult<RefreshTokenState?>(null);
            }

            var account = _resolveAccount?.Invoke(state.Account.StorageId) ?? state.Account;
            return Task.FromResult<RefreshTokenState?>(state with { Account = account });
        }
    }

    public Task<bool> TryRevokeAsync(
        string tokenHash,
        string? replacedByHash,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenHash);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            if (!_tokens.TryGetValue(tokenHash, out var state) || state.RevokedAt is not null)
            {
                return Task.FromResult(false);
            }

            _tokens[tokenHash] = state with { RevokedAt = DateTimeOffset.UtcNow };
            return Task.FromResult(true);
        }
    }

    public Task RevokeAllForAccountAsync(
        long accountStorageId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            foreach (var (hash, state) in _tokens.ToList())
            {
                if (state.Account.StorageId == accountStorageId && state.RevokedAt is null)
                {
                    _tokens[hash] = state with { RevokedAt = DateTimeOffset.UtcNow };
                }
            }
        }

        return Task.CompletedTask;
    }

    public Task DeleteExpiredAsync(CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    /// <summary>Тесты могут привязать выданный токен к реальному аккаунту.</summary>
    public void AttachAccount(string tokenHash, UserAccount account)
    {
        lock (_sync)
        {
            var state = _tokens[tokenHash];
            _tokens[tokenHash] = state with { Account = account };
        }
    }
}
