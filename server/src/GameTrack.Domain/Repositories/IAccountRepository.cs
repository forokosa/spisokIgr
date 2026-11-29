using GameTrack.Domain.Common;
using GameTrack.Domain.Enums;
using GameTrack.Domain.Models;

namespace GameTrack.Domain.Repositories;

/// <summary>
/// Абстракция хранилища учётных записей. Репозиторий пароли не проверяет:
/// он только отдаёт хеш, а проверку выполняет <c>AuthService</c> через IPasswordHasher.
/// </summary>
public interface IAccountRepository
{
    /// <summary>Есть ли аккаунт с таким email (без учёта регистра).</summary>
    Task<bool> ExistsAsync(string email, CancellationToken cancellationToken = default);

    /// <summary>Есть ли аккаунт с таким логином (без учёта регистра).</summary>
    Task<bool> ExistsByLoginAsync(string login, CancellationToken cancellationToken = default);

    Task<UserAccount?> FindAsync(string email, CancellationToken cancellationToken = default);

    Task<UserAccount?> FindByLoginAsync(string login, CancellationToken cancellationToken = default);

    Task<UserAccount?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Аккаунт и хеш пароля по логину (без учёта регистра); null — логин не найден.</summary>
    Task<AccountCredentials?> FindCredentialsByLoginAsync(
        string login,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Создаёт аккаунт с уже вычисленным хешем пароля. Роль передаёт только
    /// Domain-сервис; при регистрации это всегда <see cref="UserRole.User"/>.
    /// Занятый логин или email — <see cref="ConflictException"/>.
    /// </summary>
    Task<UserAccount> RegisterAsync(
        string login,
        string name,
        string email,
        string passwordHash,
        UserRole role,
        CancellationToken cancellationToken = default);

    Task<PagedResult<UserAccount>> ListAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<int> CountByRoleAsync(UserRole role, CancellationToken cancellationToken = default);

    Task<UserAccount> ChangeRoleAsync(
        Guid userId,
        UserRole role,
        CancellationToken cancellationToken = default);
}
