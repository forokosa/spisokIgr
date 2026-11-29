using GameTrack.Domain.Common;
using GameTrack.Domain.Enums;

namespace GameTrack.Domain.Repositories;

/// <summary>
/// Кто выполняет запрос. <see cref="UserId"/> — публичный идентификатор
/// (Guid из JWT), <see cref="Login"/> — технический логин аккаунта,
/// <see cref="Role"/> — роль из проверенного access-токена.
/// Откуда берутся значения, доменный слой не знает: это забота Presentation.
/// </summary>
public sealed record UserContext
{
    public UserContext(Guid userId, string login, UserRole role = UserRole.User)
    {
        UserId = Guard.Id(userId, nameof(userId));
        Login = Guard.NotBlank(login, nameof(login), 1, 50);
        Role = role;
    }

    public Guid UserId { get; }

    /// <summary>Технический логин: ключ accounts.login, в API не отдаётся.</summary>
    public string Login { get; }

    public UserRole Role { get; }
}
