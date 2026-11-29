using System.Security.Claims;
using GameTrack.Domain.Common;
using GameTrack.Domain.Enums;
using GameTrack.Domain.Repositories;
using GameTrack.Domain.Services;

namespace GameTrack.Api.Identity;

/// <summary>
/// Пользователь текущего HTTP-запроса из проверенных claims access-JWT.
/// Доменные сервисы получают <see cref="UserContext"/> синхронно, как и раньше.
/// </summary>
public sealed class HttpCurrentUser : IUserContextProvider
{
    private readonly IHttpContextAccessor _accessor;

    public HttpCurrentUser(IHttpContextAccessor accessor)
    {
        ArgumentNullException.ThrowIfNull(accessor);
        _accessor = accessor;
    }

    public UserContext GetRequiredUser()
    {
        var context = _accessor.HttpContext
                      ?? throw new InvalidOperationException("HTTP-контекст недоступен.");

        var principal = context.User;
        if (principal?.Identity?.IsAuthenticated != true)
        {
            throw new UnauthorizedException("Требуется вход.");
        }

        var rawId = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(rawId, out var userId) || userId == Guid.Empty)
        {
            throw new UnauthorizedException("Некорректный идентификатор пользователя.");
        }

        var login = principal.FindFirst("login")?.Value;
        if (string.IsNullOrWhiteSpace(login))
        {
            throw new UnauthorizedException("В токене отсутствует логин.");
        }

        var role = UserRoleExtensions.TryParse(principal.FindFirst("role")?.Value, out var parsed)
            ? parsed
            : UserRole.User;

        return new UserContext(userId, login, role);
    }
}
