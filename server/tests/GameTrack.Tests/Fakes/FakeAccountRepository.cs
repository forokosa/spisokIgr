using GameTrack.Domain.Common;
using GameTrack.Domain.Enums;
using GameTrack.Domain.Models;
using GameTrack.Domain.Repositories;
using GameTrack.Infrastructure.Persistence;
using GameTrack.Infrastructure.Security;

namespace GameTrack.Tests.Fakes;

/// <summary>In-memory аккаунты для unit-тестов (в рабочем коде отсутствует).</summary>
public sealed class FakeAccountRepository : IAccountRepository
{
    /// <summary>Быстрый хешер для тестов (мало итераций; формат тот же).</summary>
    public static readonly Pbkdf2PasswordHasher Hasher = new(1_000);

    private readonly object _sync = new();

    // Ключ — логин без учёта регистра.
    private readonly Dictionary<string, UserAccount> _accounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _hashes = new(StringComparer.OrdinalIgnoreCase);
    private long _nextStorageId = 1;

    public FakeAccountRepository()
    {
    }

    public FakeAccountRepository(
        string login,
        string email,
        string password,
        string name = "Алексей Игрок",
        UserRole role = UserRole.User)
    {
        Seed(login, name, email, password, role);
    }

    /// <summary>Хеш пароля, сохранённый для логина (проверка «пароль только хешем»).</summary>
    public string? GetStoredHash(string login)
    {
        lock (_sync)
        {
            return _hashes.TryGetValue(login, out var hash) ? hash : null;
        }
    }

    public UserAccount? FindByStorageId(long storageId)
    {
        lock (_sync)
        {
            return _accounts.Values.FirstOrDefault(account => account.StorageId == storageId);
        }
    }

    /// <summary>Добавляет готовый аккаунт (для тестов ролей и refresh).</summary>
    public UserAccount Seed(
        string login,
        string name,
        string email,
        string password,
        UserRole role = UserRole.User)
    {
        var normalizedEmail = Guard.Email(email, nameof(email));

        lock (_sync)
        {
            var account = new UserAccount(
                AccountIdMap.ToPublicId(login),
                name,
                normalizedEmail,
                login,
                role)
            {
                StorageId = _nextStorageId++,
                CreatedAt = DateTimeOffset.UtcNow
            };

            _accounts[login] = account;
            _hashes[login] = Hasher.Hash(password);
            return account;
        }
    }

    public Task<bool> ExistsAsync(string email, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = Guard.Email(email, nameof(email));
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            return Task.FromResult(_accounts.Values.Any(account =>
                string.Equals(account.Email, normalizedEmail, StringComparison.OrdinalIgnoreCase)));
        }
    }

    public Task<bool> ExistsByLoginAsync(string login, CancellationToken cancellationToken = default)
    {
        Guard.NotBlank(login, nameof(login), 1, 50);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            return Task.FromResult(_accounts.ContainsKey(login));
        }
    }

    public Task<UserAccount?> FindAsync(string email, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = Guard.Email(email, nameof(email));
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            return Task.FromResult(_accounts.Values.FirstOrDefault(account =>
                string.Equals(account.Email, normalizedEmail, StringComparison.OrdinalIgnoreCase)));
        }
    }

    public Task<UserAccount?> FindByLoginAsync(string login, CancellationToken cancellationToken = default)
    {
        Guard.NotBlank(login, nameof(login), 1, 50);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            return Task.FromResult(_accounts.TryGetValue(login, out var account) ? account : null);
        }
    }

    public Task<UserAccount?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        Guard.Id(userId, nameof(userId));
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            return Task.FromResult(_accounts.Values.FirstOrDefault(account => account.Id == userId));
        }
    }

    public Task<AccountCredentials?> FindCredentialsByLoginAsync(
        string login,
        CancellationToken cancellationToken = default)
    {
        Guard.NotBlank(login, nameof(login), 1, 50);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            return Task.FromResult(_accounts.TryGetValue(login, out var account)
                ? new AccountCredentials(account, _hashes[login])
                : null);
        }
    }

    public Task<UserAccount> RegisterAsync(
        string login,
        string name,
        string email,
        string passwordHash,
        UserRole role,
        CancellationToken cancellationToken = default)
    {
        var validLogin = Guard.NotBlank(login, nameof(login), 3, 50);
        var validName = Guard.NotBlank(name, nameof(name), 2, 100);
        var normalizedEmail = Guard.Email(email, nameof(email));
        Guard.NotBlank(passwordHash, nameof(passwordHash), 1, 255);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            if (_accounts.ContainsKey(validLogin))
            {
                throw new ConflictException(AuthTexts.DuplicateLogin);
            }

            if (_accounts.Values.Any(account =>
                    string.Equals(account.Email, normalizedEmail, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ConflictException(AuthTexts.DuplicateEmail);
            }

            var account = new UserAccount(
                AccountIdMap.ToPublicId(validLogin),
                validName,
                normalizedEmail,
                validLogin,
                role)
            {
                StorageId = _nextStorageId++,
                CreatedAt = DateTimeOffset.UtcNow
            };

            _accounts[validLogin] = account;
            _hashes[validLogin] = passwordHash;
            return Task.FromResult(account);
        }
    }

    public Task<PagedResult<UserAccount>> ListAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var validPage = Guard.Page(page);
        var validPageSize = Guard.PageSize(pageSize, 100);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            var all = _accounts.Values.OrderBy(account => account.StorageId).ToList();
            var items = all.Skip((validPage - 1) * validPageSize).Take(validPageSize).ToList();
            return Task.FromResult(new PagedResult<UserAccount>(items, validPage, validPageSize, all.Count));
        }
    }

    public Task<int> CountByRoleAsync(UserRole role, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            return Task.FromResult(_accounts.Values.Count(account => account.Role == role));
        }
    }

    public Task<UserAccount> ChangeRoleAsync(
        Guid userId,
        UserRole role,
        CancellationToken cancellationToken = default)
    {
        Guard.Id(userId, nameof(userId));
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            var pair = _accounts.FirstOrDefault(entry => entry.Value.Id == userId);
            if (pair.Value is null)
            {
                throw new NotFoundException("Аккаунт не найден.");
            }

            var updated = pair.Value with { Role = role };
            _accounts[pair.Key] = updated;
            return Task.FromResult(updated);
        }
    }
}
