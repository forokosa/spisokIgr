using GameTrack.Domain.Enums;

namespace GameTrack.Api.Auth;

/// <summary>Имена схемы, claims, cookie и политик — общие для аутентификации и контроллеров.</summary>
public static class AuthConstants
{
    /// <summary>Собственная схема аутентификации по cookie access_token (схема по умолчанию).</summary>
    public const string Scheme = "GameTrackCookie";

    public const string RoleClaim = "role";

    public const string LoginClaim = "login";

    /// <summary>Политика административных методов (роль admin).</summary>
    public const string AdminPolicy = "Admin";

    /// <summary>Значение роли администратора для <c>[Authorize(Roles = ...)]</c>.</summary>
    public const string AdminRole = UserRoleExtensions.AdminValue;

    /// <summary>Cookie с access-JWT.</summary>
    public const string AccessTokenCookieName = "access_token";

    /// <summary>Cookie с непрозрачным refresh-токеном.</summary>
    public const string RefreshTokenCookieName = "refresh_token";

    /// <summary>Path обеих auth-cookie.</summary>
    public const string CookiePath = "/";
}
