using System.Security.Claims;
using System.Text.Encodings.Web;
using GameTrack.Api.Contracts;
using GameTrack.Domain.Common;
using GameTrack.Domain.Enums;
using GameTrack.Domain.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace GameTrack.Api.Auth;

/// <summary>
/// Собственная схема аутентификации по cookie access_token (как в эталоне PR #6).
/// Нет cookie или токен невалиден — запрос анонимный; защищённый метод получает
/// 401 с телом <c>{"message":"Не авторизован"}</c>, нехватка роли — 403
/// <c>{"message":"Доступ запрещён"}</c>. Успешная проверка строит principal
/// с claims sub, role и login; роль доступна через <c>User.IsInRole</c>.
/// </summary>
public sealed class CookieAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private readonly IAuthTokenService _tokens;

    public CookieAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IAuthTokenService tokens)
        : base(options, logger, encoder)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        _tokens = tokens;
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var token = Request.Cookies[AuthConstants.AccessTokenCookieName];
        if (string.IsNullOrWhiteSpace(token))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var payload = _tokens.ValidateAccessToken(token);
        if (payload is null)
        {
            // Невалидный/просроченный access — запрос анонимный; 401 даст Challenge,
            // а клиент попробует /api/auth/refresh.
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, payload.UserId.ToString()),
            new Claim(AuthConstants.RoleClaim, payload.Role.ToApiValue()),
            new Claim(AuthConstants.LoginClaim, payload.Login)
        };

        var identity = new ClaimsIdentity(
            claims,
            AuthConstants.Scheme,
            AuthConstants.LoginClaim,
            AuthConstants.RoleClaim);

        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), AuthConstants.Scheme);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        await Response.WriteAsJsonAsync(new ApiErrorResponse(AuthTexts.Unauthorized));
    }

    protected override async Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        await Response.WriteAsJsonAsync(new ApiErrorResponse(AuthTexts.Forbidden));
    }
}
