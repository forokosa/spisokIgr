using System.Net;
using System.Net.Http.Json;
using GameTrack.Api.Auth;
using GameTrack.Api.Contracts;
using GameTrack.Api.Controllers;
using GameTrack.Api.Identity;
using GameTrack.Domain.Common;
using GameTrack.Domain.Enums;
using GameTrack.Domain.Models;
using GameTrack.Domain.Repositories;
using GameTrack.Domain.Services;
using GameTrack.Infrastructure.Security;
using GameTrack.Tests.Fakes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GameTrack.Tests.Presentation;

/// <summary>
/// Сквозная проверка защиты методов на настоящем HTTP-конвейере (Kestrel на
/// 127.0.0.1:случайный порт): та же схема аутентификации, политики и
/// контроллеры, что в Program.cs; хранилища — in-memory фейки.
/// </summary>
public sealed class AuthorizationPipelineTests : IAsyncLifetime
{
    private WebApplication? _app;
    private FakeAccountRepository _accounts = null!;
    private Uri _baseAddress = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development",
            ApplicationName = typeof(AuthController).Assembly.GetName().Name
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();

        _accounts = new FakeAccountRepository("demo", "demo@gametrack.app", "demo1234");
        _accounts.Seed("admin", "Админ", "admin@gametrack.app", "admin1234", UserRole.Admin);

        builder.Services.AddControllers().AddApplicationPart(typeof(AuthController).Assembly);
        builder.Services.AddGameTrackAuth(builder.Configuration, builder.Environment);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<IUserContextProvider, HttpCurrentUser>();

        // Токены — детерминированный фейк: cookie access_token = "access|id|login|role".
        builder.Services.AddSingleton<IAuthTokenService, FakeAuthTokenService>();
        builder.Services.AddSingleton<IPasswordHasher>(FakeAccountRepository.Hasher);
        builder.Services.AddSingleton<IAccountRepository>(_accounts);
        builder.Services.AddSingleton<IRefreshTokenRepository>(new FakeRefreshTokenRepository(_accounts.FindByStorageId));
        builder.Services.AddSingleton<IUserProfileRepository, FakeUserProfileRepository>();
        builder.Services.AddScoped<AuthService>();

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapControllers();

        await _app.StartAsync();

        var address = _app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!
            .Addresses.First();
        _baseAddress = new Uri(address);
    }

    public async Task DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }

    private HttpClient Client(string? accessCookie = null)
    {
        var client = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = _baseAddress };
        if (accessCookie is not null)
        {
            client.DefaultRequestHeaders.Add("Cookie", $"access_token={accessCookie}");
        }

        return client;
    }

    private string AccessFor(string login) =>
        new FakeAuthTokenService().CreateAccessToken(_accounts.FindByLoginAsync(login).Result!);

    [Theory]
    [InlineData("GET", "/api/games")]
    [InlineData("POST", "/api/games")]
    [InlineData("GET", "/api/statistics")]
    [InlineData("GET", "/api/profile")]
    [InlineData("PUT", "/api/profile")]
    [InlineData("GET", "/api/auth/me")]
    [InlineData("GET", "/api/admin/accounts")]
    public async Task ProtectedEndpoints_WithoutCookie_Return401WithMessage(string method, string path)
    {
        using var client = Client();

        using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ApiErrorResponse>();
        Assert.Equal(AuthTexts.Unauthorized, body!.Message);
    }

    [Fact]
    public async Task ProtectedEndpoint_WithForgedCookie_Returns401()
    {
        using var client = Client("forged-token");

        using var response = await client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AdminEndpoint_ForUserRole_Returns403WithMessage()
    {
        using var client = Client(AccessFor("demo"));

        using var response = await client.GetAsync("/api/admin/accounts");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ApiErrorResponse>();
        Assert.Equal(AuthTexts.Forbidden, body!.Message);
    }

    [Fact]
    public async Task AdminEndpoint_ForAdminRole_Returns200()
    {
        using var client = Client(AccessFor("admin"));

        using var response = await client.GetAsync("/api/admin/accounts");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Me_WithValidCookie_ReturnsUserAndRole()
    {
        using var client = Client(AccessFor("demo"));

        var me = await client.GetFromJsonAsync<MeResponse>("/api/auth/me");

        Assert.Equal("demo", me!.Login);
        Assert.Equal("user", me.Role);
    }

    [Fact]
    public async Task Register_WithRoleAdminInBody_StillCreatesUser()
    {
        using var client = Client();

        using var response = await client.PostAsJsonAsync("/api/auth/register", new
        {
            fullName = "Хитрый Игрок",
            login = "sneaky",
            email = "sneaky@gametrack.app",
            password = "password123",
            repeatPassword = "password123",
            role = "admin"
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var me = await response.Content.ReadFromJsonAsync<MeResponse>();
        Assert.Equal("user", me!.Role);
        Assert.Equal(UserRole.User, (await _accounts.FindByLoginAsync("sneaky"))!.Role);
    }

    [Fact]
    public async Task LoginThenMe_UsesCookieFromLoginResponse()
    {
        using var client = Client();

        using var login = await client.PostAsJsonAsync("/api/auth/login", new { login = "demo", password = "demo1234" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var access = login.Headers.GetValues("Set-Cookie")
            .First(value => value.StartsWith("access_token=", StringComparison.Ordinal))
            .Split(';')[0]["access_token=".Length..];

        using var authorized = Client(Uri.UnescapeDataString(access));
        var me = await authorized.GetFromJsonAsync<MeResponse>("/api/auth/me");
        Assert.Equal("demo", me!.Login);
    }

    [Fact]
    public async Task Register_WithInvalidBody_Returns400WithFieldErrors()
    {
        using var client = Client();

        using var response = await client.PostAsJsonAsync("/api/auth/register", new { login = "x" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ApiErrorResponse>();
        Assert.Equal(AuthTexts.InvalidData, body!.Message);
        Assert.True(body.Errors!.ContainsKey("login"));
        Assert.True(body.Errors.ContainsKey("password"));
    }
}
