using System.Globalization;
using GameTrack.Domain.Enums;
using GameTrack.Domain.Models;
using GameTrack.Domain.Services;

namespace GameTrack.Tests.Fakes;

/// <summary>
/// Детерминированный выпуск токенов для unit-тестов: без JWT и без БД.
/// Access-токен кодирует Guid, логин и роль; refresh-токен — обычная строка.
/// </summary>
public sealed class FakeAuthTokenService : IAuthTokenService
{
    public string CreateAccessToken(UserAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return string.Join(
            '|',
            "access",
            account.Id.ToString("D", CultureInfo.InvariantCulture),
            account.Login,
            account.Role.ToApiValue());
    }

    public AccessTokenPayload? ValidateAccessToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var parts = token.Split('|');
        if (parts.Length != 4 || parts[0] != "access")
        {
            return null;
        }

        if (!Guid.TryParse(parts[1], out var userId)
            || !UserRoleExtensions.TryParse(parts[3], out var role))
        {
            return null;
        }

        return new AccessTokenPayload(userId, parts[2], role);
    }

    public RefreshTokenGrant CreateRefreshToken()
    {
        var value = $"refresh-{Guid.NewGuid():N}";
        return new RefreshTokenGrant(
            value,
            HashRefreshToken(value),
            DateTimeOffset.UtcNow.AddDays(7));
    }

    public string HashRefreshToken(string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        return token;
    }
}
