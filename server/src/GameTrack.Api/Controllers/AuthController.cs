using GameTrack.Api.Auth;
using GameTrack.Api.Contracts;
using GameTrack.Domain.Common;
using GameTrack.Domain.Models;
using GameTrack.Domain.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GameTrack.Api.Controllers;

/// <summary>
/// Аутентификация (по эталону PR #6): register / login / refresh / logout / me.
/// Анонимны register, login, refresh и logout; me — любая аутентифицированная роль.
///
/// POST /api/auth/register:
///  1. лимит регистраций (5/час с IP) до разбора тела — 429;
///  2. все поля проверяются сразу — 400 {message, errors};
///  3. занятый логин — 409 (раньше email), занятый email — 409;
///  4. роль всегда user, пароль хешируется, обе cookie, 201 + MeResponse.
///
/// POST /api/auth/login: ровно одна проверка пароля; успех — 200 + обе cookie;
/// отказ — 401 «Неверный логин или пароль» либо 429 после 5 неудач за 15 минут
/// по паре «логин + IP».
///
/// POST /api/auth/refresh: по refresh-cookie выдаётся НОВАЯ access-cookie, 204;
/// refresh не ротируется. Нет/неизвестен/отозван/истёк — 401 без Set-Cookie.
///
/// POST /api/auth/logout: идемпотентен, валидный access не нужен; живой refresh
/// отзывается, обе cookie очищаются, всегда 204.
/// </summary>
[ApiController]
[Route("api/auth")]
[Produces("application/json")]
public sealed class AuthController : ControllerBase
{
    private readonly AuthService _auth;
    private readonly AuthCookieService _cookies;
    private readonly IUserContextProvider _currentUser;
    private readonly RegisterLimiter _registerLimiter;
    private readonly LoginFailureLimiter _loginFailures;

    public AuthController(
        AuthService auth,
        AuthCookieService cookies,
        IUserContextProvider currentUser,
        RegisterLimiter registerLimiter,
        LoginFailureLimiter loginFailures)
    {
        _auth = auth ?? throw new ArgumentNullException(nameof(auth));
        _cookies = cookies ?? throw new ArgumentNullException(nameof(cookies));
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
        _registerLimiter = registerLimiter ?? throw new ArgumentNullException(nameof(registerLimiter));
        _loginFailures = loginFailures ?? throw new ArgumentNullException(nameof(loginFailures));
    }

    /// <summary>Регистрация нового пользователя (роль всегда user).</summary>
    [AllowAnonymous]
    [HttpPost("register")]
    [ProducesResponseType(typeof(MeResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Register(
        [FromBody] RegisterRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (!_registerLimiter.TryAcquire(ClientIp.Of(HttpContext)))
        {
            return RateLimited();
        }

        request ??= new RegisterRequest();

        try
        {
            var session = await _auth.RegisterAsync(
                new RegisterDraft(
                    request.FullName,
                    request.Login,
                    request.Email,
                    request.Password,
                    request.RepeatPassword),
                cancellationToken);

            IssueCookies(session);
            return StatusCode(StatusCodes.Status201Created, MeResponse.FromDomain(session.User));
        }
        catch (ValidationException exception)
        {
            return BadRequest(new ApiErrorResponse(exception.Message, exception.Errors));
        }
        catch (ConflictException exception)
        {
            return Conflict(new ApiErrorResponse(exception.Message));
        }
    }

    /// <summary>Вход по логину и паролю.</summary>
    [AllowAnonymous]
    [HttpPost("login")]
    [ProducesResponseType(typeof(MeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Login(
        [FromBody] LoginRequest? request,
        CancellationToken cancellationToken = default)
    {
        request ??= new LoginRequest();

        try
        {
            var session = await _auth.LoginAsync(request.Login, request.Password, cancellationToken);
            IssueCookies(session);
            return Ok(MeResponse.FromDomain(session.User));
        }
        catch (UnauthorizedException exception)
        {
            // Лимитер опрашивается только после проверки пароля: по времени
            // ответа 429 неотличим от 401.
            var ip = ClientIp.Of(HttpContext);
            if (_loginFailures.ShouldBlock(request.Login, ip))
            {
                return RateLimited();
            }

            _loginFailures.RegisterFailure(request.Login, ip);
            return Unauthorized(new ApiErrorResponse(exception.Message));
        }
    }

    /// <summary>Новая access-cookie по refresh-cookie.</summary>
    [AllowAnonymous]
    [HttpPost("refresh")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh(CancellationToken cancellationToken = default)
    {
        try
        {
            var accessToken = await _auth.RefreshAsync(_cookies.ReadRefreshToken(Request), cancellationToken);
            _cookies.SetAccess(Response, accessToken);
            return NoContent();
        }
        catch (UnauthorizedException exception)
        {
            return Unauthorized(new ApiErrorResponse(exception.Message));
        }
    }

    /// <summary>Выход: отзыв refresh-токена и очистка cookie. Всегда 204.</summary>
    [AllowAnonymous]
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken = default)
    {
        await _auth.LogoutAsync(_cookies.ReadRefreshToken(Request), cancellationToken);
        _cookies.Clear(Response);
        return NoContent();
    }

    /// <summary>Текущий пользователь и его роль (данные берутся из БД).</summary>
    [Authorize]
    [HttpGet("me")]
    [ProducesResponseType(typeof(MeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Me(CancellationToken cancellationToken = default)
    {
        try
        {
            var context = _currentUser.GetRequiredUser();
            var account = await _auth.GetByLoginAsync(context.Login, cancellationToken);
            return Ok(MeResponse.FromDomain(account));
        }
        catch (UnauthorizedException exception)
        {
            return Unauthorized(new ApiErrorResponse(exception.Message));
        }
    }

    private void IssueCookies(AuthSession session)
    {
        _cookies.SetAccess(Response, session.AccessToken);
        _cookies.SetRefresh(Response, session.RefreshToken);
    }

    private ObjectResult RateLimited() =>
        StatusCode(StatusCodes.Status429TooManyRequests, new ApiErrorResponse(AuthTexts.RateLimited));
}
