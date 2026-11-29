using GameTrack.Domain.Enums;

namespace GameTrack.Domain.Models;

/// <summary>Выданная сессия: пользователь и пара токенов (токены уходят только в cookie).</summary>
public sealed record AuthSession(
    UserAccount User,
    string AccessToken,
    string RefreshToken,
    DateTimeOffset RefreshExpiresAt);

/// <summary>
/// Зарегистрированный аккаунт без секретных данных.
/// <paramref name="Login"/> — логин, по которому выполняется вход (уникален без учёта регистра).
/// <see cref="StorageId"/> — внутренний bigint-ключ accounts.id; нужен
/// репозиторию refresh-токенов и никогда не сериализуется в ответ API.
/// </summary>
public sealed record UserAccount(
    Guid Id,
    string Name,
    string Email,
    string Login = "",
    UserRole Role = UserRole.User)
{
    public string Login { get; init; } = string.IsNullOrWhiteSpace(Login) ? Email : Login;

    public long StorageId { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}

/// <summary>Аккаунт вместе с хешем пароля — только для проверки входа.</summary>
public sealed record AccountCredentials(UserAccount Account, string PasswordHash);

/// <summary>Данные формы регистрации. Роли здесь нет: клиент не может её выбрать.</summary>
public sealed record RegisterDraft(
    string? FullName,
    string? Login,
    string? Email,
    string? Password,
    string? RepeatPassword);

/// <summary>Проверенные claims access-токена.</summary>
public sealed record AccessTokenPayload(Guid UserId, string Login, UserRole Role);

/// <summary>Новый непрозрачный refresh-токен и его хеш для хранения в БД.</summary>
public sealed record RefreshTokenGrant(string Value, string Hash, DateTimeOffset ExpiresAt);

/// <summary>Состояние refresh-токена вместе с аккаунтом-владельцем.</summary>
public sealed record RefreshTokenState(
    UserAccount Account,
    string TokenHash,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? RevokedAt);
