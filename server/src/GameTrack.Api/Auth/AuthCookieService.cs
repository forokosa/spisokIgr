using GameTrack.Infrastructure.Security;
using Microsoft.Extensions.Options;

namespace GameTrack.Api.Auth;

/// <summary>
/// Запись и удаление auth-cookie (по эталону PR #6): обе cookie — HttpOnly,
/// SameSite=Strict, Path=/; Secure — если окружение не Development;
/// Max-Age равен сроку жизни токена (access — AccessTtlMinutes,
/// refresh — RefreshTtlDays). Удаление — Max-Age=0 с теми же атрибутами,
/// иначе браузер не сопоставит удаляемую cookie с установленной.
/// </summary>
public sealed class AuthCookieService
{
    private readonly AuthOptions _options;
    private readonly IHostEnvironment _environment;

    public AuthCookieService(IOptions<AuthOptions> options, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);
        _options = options.Value;
        _environment = environment;
    }

    public void SetAccess(HttpResponse response, string accessToken)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentException.ThrowIfNullOrEmpty(accessToken);
        Append(response, AuthConstants.AccessTokenCookieName, accessToken, TimeSpan.FromMinutes(_options.AccessTtlMinutes));
    }

    public void SetRefresh(HttpResponse response, string refreshToken)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentException.ThrowIfNullOrEmpty(refreshToken);
        Append(response, AuthConstants.RefreshTokenCookieName, refreshToken, TimeSpan.FromDays(_options.RefreshTtlDays));
    }

    public void Clear(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        Append(response, AuthConstants.AccessTokenCookieName, string.Empty, TimeSpan.Zero);
        Append(response, AuthConstants.RefreshTokenCookieName, string.Empty, TimeSpan.Zero);
    }

    public string? ReadRefreshToken(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Cookies.TryGetValue(AuthConstants.RefreshTokenCookieName, out var token)
               && !string.IsNullOrWhiteSpace(token)
            ? token
            : null;
    }

    private void Append(HttpResponse response, string name, string value, TimeSpan maxAge)
    {
        response.Cookies.Append(name, value, new CookieOptions
        {
            Path = AuthConstants.CookiePath,
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = !_environment.IsDevelopment(),
            IsEssential = true,
            MaxAge = maxAge,
        });
    }
}
