using GameTrack.Api.Auth;
using GameTrack.Api.Contracts;
using GameTrack.Api.Controllers;
using GameTrack.Domain.Common;
using GameTrack.Domain.Services;
using GameTrack.Infrastructure.Persistence;
using GameTrack.Infrastructure.Security;
using GameTrack.Tests.Fakes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace GameTrack.Tests.Presentation;

public sealed class AuthControllerTests
{
    private sealed record Harness(
        AuthController Controller,
        FakeAccountRepository Accounts,
        FakeRefreshTokenRepository RefreshTokens,
        DefaultHttpContext Http);

    private static Harness CreateHarness(string environment = "Development")
    {
        var profiles = new FakeUserProfileRepository();
        var accounts = new FakeAccountRepository("demo", "demo@gametrack.app", "demo1234");
        var refreshTokens = new FakeRefreshTokenRepository(accounts.FindByStorageId);

        var service = new AuthService(
            profiles,
            accounts,
            refreshTokens,
            FakeAccountRepository.Hasher,
            new FakeAuthTokenService());

        var http = new DefaultHttpContext();
        http.Response.Body = new MemoryStream();
        http.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;

        var controller = new AuthController(
            service,
            CreateCookies(environment),
            new FakeUserContextProvider(AccountIdMap.DemoUserId, AccountIdMap.DemoLogin),
            new RegisterLimiter(TimeProvider.System),
            new LoginFailureLimiter(TimeProvider.System))
        {
            ControllerContext = new ControllerContext { HttpContext = http }
        };

        return new Harness(controller, accounts, refreshTokens, http);
    }

    private static AuthCookieService CreateCookies(string environment = "Development") =>
        new(
            Options.Create(new AuthOptions { AccessTtlMinutes = 15, RefreshTtlDays = 7 }),
            new TestHostEnvironment(environment));

    private static LoginRequest LoginBody(string? login = "demo", string? password = "demo1234")
        => new() { Login = login, Password = password };

    private static RegisterRequest RegisterBody(
        string? fullName = "Новый Игрок",
        string? login = "newplayer",
        string? email = "new@gametrack.app",
        string? password = "password123",
        string? repeatPassword = "password123")
        => new()
        {
            FullName = fullName,
            Login = login,
            Email = email,
            Password = password,
            RepeatPassword = repeatPassword
        };

    private static string SetCookieHeader(DefaultHttpContext http) =>
        string.Join('\n', http.Response.Headers.SetCookie.ToArray());

    // ------------------------------------------------------------------
    // Вход
    // ------------------------------------------------------------------

    [Fact]
    public async Task Login_WithValidCredentials_ReturnsMeAndSetsHttpOnlyCookies()
    {
        var harness = CreateHarness();

        var result = await harness.Controller.Login(LoginBody());

        var ok = Assert.IsType<OkObjectResult>(result);
        var me = Assert.IsType<MeResponse>(ok.Value);
        Assert.Equal("demo", me.Login);
        Assert.Equal("demo@gametrack.app", me.Email);
        Assert.Equal("user", me.Role);

        var setCookie = SetCookieHeader(harness.Http);
        Assert.Contains("access_token=", setCookie, StringComparison.Ordinal);
        Assert.Contains("refresh_token=", setCookie, StringComparison.Ordinal);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secure", setCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Login_OutsideDevelopment_SetsSecureCookies()
    {
        var harness = CreateHarness("Production");

        await harness.Controller.Login(LoginBody());

        Assert.Contains("secure", SetCookieHeader(harness.Http), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("demo", "wrong-password1")]
    [InlineData("unknown", "demo1234")]
    [InlineData(null, null)]
    public async Task Login_WithBadCredentials_ReturnsUnauthorizedWithCommonText(string? login, string? password)
    {
        var harness = CreateHarness();

        var result = await harness.Controller.Login(LoginBody(login, password));

        var unauthorized = Assert.IsType<UnauthorizedObjectResult>(result);
        var body = Assert.IsType<ApiErrorResponse>(unauthorized.Value);
        Assert.Equal(AuthTexts.InvalidCredentials, body.Message);
        Assert.Equal(0, harness.Http.Response.Headers.SetCookie.Count);
    }

    [Fact]
    public async Task Login_WithNullBody_ReturnsUnauthorized()
    {
        var harness = CreateHarness();

        var result = await harness.Controller.Login(null);

        Assert.IsType<UnauthorizedObjectResult>(result);
    }

    [Fact]
    public async Task Login_AfterFiveFailures_ReturnsTooManyRequests()
    {
        var harness = CreateHarness();

        for (var attempt = 0; attempt < LoginFailureLimiter.Limit; attempt++)
        {
            Assert.IsType<UnauthorizedObjectResult>(
                await harness.Controller.Login(LoginBody(password: "wrong-password1")));
        }

        var blocked = Assert.IsType<ObjectResult>(
            await harness.Controller.Login(LoginBody(password: "wrong-password1")));
        Assert.Equal(StatusCodes.Status429TooManyRequests, blocked.StatusCode);

        // Верный пароль лимитер не блокирует.
        Assert.IsType<OkObjectResult>(await harness.Controller.Login(LoginBody()));
    }

    // ------------------------------------------------------------------
    // Регистрация
    // ------------------------------------------------------------------

    [Fact]
    public async Task Register_WithValidData_ReturnsCreatedUserAndSetsCookies()
    {
        var harness = CreateHarness();

        var result = await harness.Controller.Register(RegisterBody());

        var created = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        var me = Assert.IsType<MeResponse>(created.Value);
        Assert.Equal("newplayer", me.Login);
        Assert.Equal("Новый Игрок", me.FullName);
        Assert.Equal("new@gametrack.app", me.Email);
        Assert.Equal("user", me.Role);
        Assert.Contains("access_token=", SetCookieHeader(harness.Http), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Register_WithInvalidFields_ReturnsAllErrors()
    {
        var harness = CreateHarness();

        var result = await harness.Controller.Register(RegisterBody(
            fullName: "",
            login: "a b",
            email: "not-an-email",
            password: "short",
            repeatPassword: "other"));

        var bad = Assert.IsType<BadRequestObjectResult>(result);
        var body = Assert.IsType<ApiErrorResponse>(bad.Value);
        Assert.Equal(AuthTexts.InvalidData, body.Message);
        Assert.NotNull(body.Errors);
        Assert.Equal(5, body.Errors!.Count);
    }

    [Fact]
    public async Task Register_WithNullBody_ReturnsBadRequest()
    {
        var harness = CreateHarness();

        var result = await harness.Controller.Register(null);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Register_WithTakenLogin_ReturnsConflict()
    {
        var harness = CreateHarness();

        var result = await harness.Controller.Register(RegisterBody(login: "demo", email: "x@gametrack.app"));

        var conflict = Assert.IsType<ConflictObjectResult>(result);
        Assert.Equal(AuthTexts.DuplicateLogin, Assert.IsType<ApiErrorResponse>(conflict.Value).Message);
    }

    [Fact]
    public async Task Register_WithTakenEmail_ReturnsConflict()
    {
        var harness = CreateHarness();

        var result = await harness.Controller.Register(RegisterBody(email: "demo@gametrack.app"));

        var conflict = Assert.IsType<ConflictObjectResult>(result);
        Assert.Equal(AuthTexts.DuplicateEmail, Assert.IsType<ApiErrorResponse>(conflict.Value).Message);
    }

    [Fact]
    public async Task Register_SixthAttemptFromSameIp_ReturnsTooManyRequests()
    {
        var harness = CreateHarness();

        for (var attempt = 0; attempt < RegisterLimiter.Limit; attempt++)
        {
            await harness.Controller.Register(RegisterBody(login: $"player{attempt}", email: $"p{attempt}@gametrack.app"));
        }

        var blocked = Assert.IsType<ObjectResult>(await harness.Controller.Register(RegisterBody()));
        Assert.Equal(StatusCodes.Status429TooManyRequests, blocked.StatusCode);
    }

    // ------------------------------------------------------------------
    // Refresh, выход, me
    // ------------------------------------------------------------------

    [Fact]
    public async Task Refresh_WithCookie_ReturnsNoContentAndNewAccessCookieOnly()
    {
        var harness = CreateHarness();
        Assert.IsType<OkObjectResult>(await harness.Controller.Login(LoginBody()));
        var token = ReadRefreshCookie(harness.Http);

        var http = new DefaultHttpContext();
        http.Request.Headers.Cookie = $"refresh_token={token}";
        harness.Controller.ControllerContext = new ControllerContext { HttpContext = http };

        var result = await harness.Controller.Refresh();

        Assert.IsType<NoContentResult>(result);
        var setCookie = SetCookieHeader(http);
        Assert.Contains("access_token=", setCookie, StringComparison.Ordinal);
        Assert.DoesNotContain("refresh_token=", setCookie, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refresh_WithoutCookie_ReturnsUnauthorizedWithoutSetCookie()
    {
        var harness = CreateHarness();

        var result = await harness.Controller.Refresh();

        Assert.IsType<UnauthorizedObjectResult>(result);
        Assert.Equal(0, harness.Http.Response.Headers.SetCookie.Count);
    }

    [Fact]
    public async Task Logout_RevokesRefreshAndClearsCookies()
    {
        var harness = CreateHarness();
        Assert.IsType<OkObjectResult>(await harness.Controller.Login(LoginBody()));
        var token = ReadRefreshCookie(harness.Http);

        var http = new DefaultHttpContext();
        http.Request.Headers.Cookie = $"refresh_token={token}";
        harness.Controller.ControllerContext = new ControllerContext { HttpContext = http };

        Assert.IsType<NoContentResult>(await harness.Controller.Logout());
        var setCookie = SetCookieHeader(http);
        Assert.Contains("access_token=;", setCookie, StringComparison.Ordinal);
        Assert.Contains("max-age=0", setCookie, StringComparison.OrdinalIgnoreCase);

        // Отозванный refresh больше не работает.
        Assert.IsType<UnauthorizedObjectResult>(await harness.Controller.Refresh());
    }

    [Fact]
    public async Task Logout_WithoutCookie_IsIdempotent()
    {
        var harness = CreateHarness();

        Assert.IsType<NoContentResult>(await harness.Controller.Logout());
        Assert.IsType<NoContentResult>(await harness.Controller.Logout());
    }

    [Fact]
    public async Task Me_ReturnsCurrentAccountWithRole()
    {
        var harness = CreateHarness();

        var result = await harness.Controller.Me();

        var ok = Assert.IsType<OkObjectResult>(result);
        var me = Assert.IsType<MeResponse>(ok.Value);
        Assert.Equal("demo", me.Login);
        Assert.Equal("user", me.Role);
    }

    [Fact]
    public void Constructor_WithNullService_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new AuthController(
            null!,
            CreateCookies(),
            new FakeUserContextProvider(Guid.NewGuid()),
            new RegisterLimiter(TimeProvider.System),
            new LoginFailureLimiter(TimeProvider.System)));
    }

    private static string? ReadRefreshCookie(DefaultHttpContext context)
    {
        var header = context.Response.Headers.SetCookie
            .FirstOrDefault(value => value?.StartsWith("refresh_token=", StringComparison.Ordinal) == true);

        return header?.Split(';')[0]["refresh_token=".Length..];
    }
}
