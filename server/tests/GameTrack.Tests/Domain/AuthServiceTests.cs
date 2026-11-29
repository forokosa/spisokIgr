using GameTrack.Domain.Common;
using GameTrack.Domain.Enums;
using GameTrack.Domain.Models;
using GameTrack.Domain.Repositories;
using GameTrack.Domain.Services;
using GameTrack.Tests.Fakes;

namespace GameTrack.Tests.Domain;

public sealed class AuthServiceTests
{
    private static AuthService CreateService(
        out FakeUserProfileRepository profiles,
        out FakeAccountRepository accounts,
        out FakeRefreshTokenRepository refreshTokens)
    {
        profiles = new FakeUserProfileRepository();
        accounts = new FakeAccountRepository("demo", "demo@gametrack.app", "demo1234");
        refreshTokens = new FakeRefreshTokenRepository(accounts.FindByStorageId);

        return new AuthService(
            profiles,
            accounts,
            refreshTokens,
            FakeAccountRepository.Hasher,
            new FakeAuthTokenService());
    }

    private static AuthService CreateService() => CreateService(out _, out _, out _);

    private static RegisterDraft Draft(
        string? fullName = "Новый Игрок",
        string? login = "newplayer",
        string? email = "new@gametrack.app",
        string? password = "password123",
        string? repeatPassword = "password123")
        => new(fullName, login, email, password, repeatPassword);

    [Fact]
    public void Constructor_WithNullProfiles_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new AuthService(
            null!,
            new FakeAccountRepository(),
            new FakeRefreshTokenRepository(),
            FakeAccountRepository.Hasher,
            new FakeAuthTokenService()));
    }

    [Fact]
    public void Constructor_WithNullAccounts_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new AuthService(
            new FakeUserProfileRepository(),
            null!,
            new FakeRefreshTokenRepository(),
            FakeAccountRepository.Hasher,
            new FakeAuthTokenService()));
    }

    // ------------------------------------------------------------------
    // Регистрация
    // ------------------------------------------------------------------

    [Fact]
    public async Task RegisterAsync_WithValidData_CreatesUserAccountProfileAndSession()
    {
        var service = CreateService(out var profiles, out _, out _);

        var session = await service.RegisterAsync(Draft(fullName: "  Новый Игрок  ", login: " newplayer "));

        Assert.Equal("newplayer", session.User.Login);
        Assert.Equal("Новый Игрок", session.User.Name);
        Assert.Equal("new@gametrack.app", session.User.Email);
        Assert.Equal(UserRole.User, session.User.Role);
        Assert.False(string.IsNullOrWhiteSpace(session.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(session.RefreshToken));

        var profile = await profiles.GetAsync(new UserContext(session.User.Id, session.User.Login));
        Assert.NotNull(profile);
        Assert.Equal("Новый Игрок", profile!.Name);
    }

    [Fact]
    public async Task RegisterAsync_StoresOnlyPasswordHash()
    {
        var service = CreateService(out _, out var accounts, out _);

        await service.RegisterAsync(Draft());

        var stored = accounts.GetStoredHash("newplayer");
        Assert.NotNull(stored);
        Assert.StartsWith("pbkdf2-sha256$", stored);
        Assert.DoesNotContain("password123", stored);
    }

    [Fact]
    public async Task RegisterAsync_AlwaysCreatesUserRole()
    {
        var service = CreateService();

        var session = await service.RegisterAsync(Draft());

        Assert.Equal(UserRole.User, session.User.Role);
    }

    [Fact]
    public async Task RegisterAsync_WithEmptyDraft_ReturnsAllFieldErrorsAtOnce()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ValidationException>(
            () => service.RegisterAsync(new RegisterDraft(null, null, null, null, null)));

        Assert.Equal(AuthTexts.InvalidData, exception.Message);
        Assert.Equal(
            new[] { "fullName", "login", "email", "password", "repeatPassword" }.Order(),
            exception.Errors.Keys.Order());
        Assert.All(exception.Errors.Values, texts => Assert.Contains(AuthTexts.Required, texts));
    }

    [Fact]
    public async Task RegisterAsync_WithMismatchedRepeatPassword_ReturnsRepeatPasswordError()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ValidationException>(
            () => service.RegisterAsync(Draft(repeatPassword: "password124")));

        var texts = Assert.Single(exception.Errors).Value;
        Assert.Equal(AuthTexts.PasswordMismatch, Assert.Single(texts));
    }

    [Theory]
    [InlineData("ab", AuthTexts.LoginLength)]
    [InlineData("bad login", AuthTexts.LoginCharset)]
    [InlineData("логин", AuthTexts.LoginCharset)]
    public async Task RegisterAsync_WithInvalidLogin_ReturnsLoginError(string login, string expected)
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ValidationException>(
            () => service.RegisterAsync(Draft(login: login)));

        Assert.Contains(expected, exception.Errors["login"]);
    }

    [Theory]
    [InlineData("short1", AuthTexts.PasswordLength)]
    [InlineData("onlyletters", AuthTexts.PasswordComposition)]
    [InlineData("1234567890", AuthTexts.PasswordComposition)]
    public async Task RegisterAsync_WithWeakPassword_ReturnsPasswordError(string password, string expected)
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ValidationException>(
            () => service.RegisterAsync(Draft(password: password, repeatPassword: password)));

        Assert.Contains(expected, exception.Errors["password"]);
    }

    [Fact]
    public async Task RegisterAsync_WithInvalidEmail_ReturnsEmailError()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ValidationException>(
            () => service.RegisterAsync(Draft(email: "not-an-email")));

        Assert.Contains(AuthTexts.EmailFormat, exception.Errors["email"]);
    }

    [Fact]
    public async Task RegisterAsync_WithTakenLoginInOtherCase_ThrowsConflict()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ConflictException>(
            () => service.RegisterAsync(Draft(login: "DEMO", email: "other@gametrack.app")));

        Assert.Equal(AuthTexts.DuplicateLogin, exception.Message);
    }

    [Fact]
    public async Task RegisterAsync_WithTakenEmail_ThrowsConflict()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ConflictException>(
            () => service.RegisterAsync(Draft(email: "DEMO@gametrack.app")));

        Assert.Equal(AuthTexts.DuplicateEmail, exception.Message);
    }

    [Fact]
    public async Task RegisterAsync_WithTakenLoginAndEmail_ReportsLoginFirst()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ConflictException>(
            () => service.RegisterAsync(Draft(login: "demo", email: "demo@gametrack.app")));

        Assert.Equal(AuthTexts.DuplicateLogin, exception.Message);
    }

    // ------------------------------------------------------------------
    // Вход
    // ------------------------------------------------------------------

    [Fact]
    public async Task LoginAsync_WithValidCredentials_ReturnsSession()
    {
        var service = CreateService();

        var session = await service.LoginAsync(" Demo ", "demo1234");

        Assert.Equal("demo", session.User.Login);
        Assert.False(string.IsNullOrWhiteSpace(session.AccessToken));
    }

    [Fact]
    public async Task LoginAsync_AfterRegistration_ReturnsSession()
    {
        var service = CreateService();
        await service.RegisterAsync(Draft());

        var session = await service.LoginAsync("newplayer", "password123");

        Assert.Equal("new@gametrack.app", session.User.Email);
    }

    [Theory]
    [InlineData("demo", "wrong-password1")]
    [InlineData("unknown", "demo1234")]
    [InlineData("", "")]
    [InlineData(null, null)]
    public async Task LoginAsync_WithBadCredentials_ThrowsUnauthorizedWithSameText(string? login, string? password)
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<UnauthorizedException>(
            () => service.LoginAsync(login, password));

        Assert.Equal(AuthTexts.InvalidCredentials, exception.Message);
    }

    [Fact]
    public async Task LoginAsync_DoesNotOverwriteOtherProfiles()
    {
        var service = CreateService(out var profiles, out _, out _);

        var registered = await service.RegisterAsync(Draft());
        var demoSession = await service.LoginAsync("demo", "demo1234");

        var registeredProfile = await profiles.GetAsync(
            new UserContext(registered.User.Id, registered.User.Login));
        Assert.NotNull(registeredProfile);
        Assert.Equal("Новый Игрок", registeredProfile!.Name);
        Assert.NotEqual(demoSession.User.Id, registered.User.Id);
    }

    // ------------------------------------------------------------------
    // Refresh и выход
    // ------------------------------------------------------------------

    [Fact]
    public async Task RefreshAsync_WithLiveToken_ReturnsNewAccessToken()
    {
        var service = CreateService();
        var session = await service.LoginAsync("demo", "demo1234");

        var access = await service.RefreshAsync(session.RefreshToken);

        Assert.False(string.IsNullOrWhiteSpace(access));
        // Refresh не ротируется: тот же токен работает повторно.
        Assert.False(string.IsNullOrWhiteSpace(await service.RefreshAsync(session.RefreshToken)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("unknown-token")]
    public async Task RefreshAsync_WithMissingOrUnknownToken_ThrowsUnauthorized(string? token)
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<UnauthorizedException>(() => service.RefreshAsync(token));

        Assert.Equal(AuthTexts.Unauthorized, exception.Message);
    }

    [Fact]
    public async Task RefreshAsync_AfterLogout_ThrowsUnauthorized()
    {
        var service = CreateService();
        var session = await service.LoginAsync("demo", "demo1234");

        await service.LogoutAsync(session.RefreshToken);

        await Assert.ThrowsAsync<UnauthorizedException>(() => service.RefreshAsync(session.RefreshToken));
    }

    [Fact]
    public async Task LogoutAsync_IsIdempotent()
    {
        var service = CreateService();

        await service.LogoutAsync(null);
        await service.LogoutAsync("unknown-token");
    }

    [Fact]
    public async Task GetByLoginAsync_WithDeletedAccount_ThrowsUnauthorized()
    {
        var service = CreateService();

        await Assert.ThrowsAsync<UnauthorizedException>(() => service.GetByLoginAsync("ghost"));
    }

    // ------------------------------------------------------------------
    // Роли
    // ------------------------------------------------------------------

    [Fact]
    public async Task ChangeRoleAsync_PromotesUserToAdmin()
    {
        var service = CreateService(out _, out var accounts, out _);
        var admin = accounts.Seed("admin", "Админ", "admin@gametrack.app", "admin1234", UserRole.Admin);
        var demo = await accounts.FindByLoginAsync("demo");

        var updated = await service.ChangeRoleAsync(admin.Id, demo!.Id, UserRole.Admin);

        Assert.Equal(UserRole.Admin, updated.Role);
    }

    [Fact]
    public async Task ChangeRoleAsync_PreventingSelfDemotion_ThrowsConflict()
    {
        var service = CreateService(out _, out var accounts, out _);
        var admin = accounts.Seed("admin", "Админ", "admin@gametrack.app", "admin1234", UserRole.Admin);

        await Assert.ThrowsAsync<ConflictException>(
            () => service.ChangeRoleAsync(admin.Id, admin.Id, UserRole.User));
    }

    [Fact]
    public async Task ChangeRoleAsync_RemovingLastAdmin_ThrowsConflict()
    {
        var service = CreateService(out _, out var accounts, out _);
        var admin = accounts.Seed("admin", "Админ", "admin@gametrack.app", "admin1234", UserRole.Admin);
        var other = accounts.Seed("other", "Другой", "other@gametrack.app", "other1234", UserRole.Admin);

        await service.ChangeRoleAsync(admin.Id, other.Id, UserRole.User);

        await Assert.ThrowsAsync<ConflictException>(
            () => service.ChangeRoleAsync(other.Id, admin.Id, UserRole.User));
    }
}
