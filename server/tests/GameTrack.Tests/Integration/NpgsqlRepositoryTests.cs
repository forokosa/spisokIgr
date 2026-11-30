using GameTrack.Domain.Common;
using GameTrack.Domain.Models;
using GameTrack.Domain.Repositories;
using GameTrack.Infrastructure.Persistence;
using GameTrack.Infrastructure.Security;
using Npgsql;

namespace GameTrack.Tests.Integration;

/// <summary>
/// Интеграционные тесты SQL-репозиториев (IAccountRepository,
/// IUserProfileRepository) на реальном PostgreSQL.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class NpgsqlAccountRepositoryTests
{
    private readonly PostgresFixture _fixture;

    public NpgsqlAccountRepositoryTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    /// <summary>Тот же формат, что и в сиде; итерации читаются из хеша.</summary>
    internal static readonly Pbkdf2PasswordHasher Hasher = new(1_000);

    private NpgsqlAccountRepository CreateRepository()
        => new(_fixture.DataSource);

    [Fact]
    public async Task DemoAccount_IsFoundAndPasswordVerified()
    {
        PostgresSkip.Require();
        var repository = CreateRepository();

        Assert.True(await repository.ExistsAsync("demo@gametrack.app"));

        var account = await repository.FindAsync("DEMO@gametrack.app");
        Assert.NotNull(account);
        Assert.Equal("demo@gametrack.app", account!.Email);
        Assert.Equal("Алексей Игрок", account.Name);
        Assert.Equal(AccountIdMap.DemoUserId, account.Id);
        Assert.Equal(GameTrack.Domain.Enums.UserRole.User, account.Role);
        Assert.True(account.StorageId > 0);

        var credentials = await repository.FindCredentialsByLoginAsync("Demo");
        Assert.NotNull(credentials);
        Assert.Equal(account.Id, credentials!.Account.Id);
        Assert.True(Hasher.Verify("demo1234", credentials.PasswordHash));
        Assert.False(Hasher.Verify("wrong-password", credentials.PasswordHash));
    }

    [Fact]
    public async Task AdminAccount_IsSeededWithAdminRole()
    {
        PostgresSkip.Require();
        var repository = CreateRepository();

        var credentials = await repository.FindCredentialsByLoginAsync("admin");

        Assert.NotNull(credentials);
        Assert.Equal(GameTrack.Domain.Enums.UserRole.Admin, credentials!.Account.Role);
        Assert.True(Hasher.Verify("admin1234", credentials.PasswordHash));
    }

    [Fact]
    public async Task RegisterAsync_PersistsAccountWithHashedPassword()
    {
        PostgresSkip.Require();
        var repository = CreateRepository();
        var email = $"player-{Guid.NewGuid():N}@gametrack.app";
        var hash = Hasher.Hash("secret123");
        var login = $"player{Guid.NewGuid():N}"[..20];

        var account = await repository.RegisterAsync(
            login,
            "Новый Игрок",
            email,
            hash,
            GameTrack.Domain.Enums.UserRole.User);

        Assert.NotEqual(Guid.Empty, account.Id);
        Assert.Equal(email, account.Email);
        Assert.Equal("Новый Игрок", account.Name);
        Assert.Equal(GameTrack.Domain.Enums.UserRole.User, account.Role);

        Assert.True(await repository.ExistsAsync(email));
        Assert.True(await repository.ExistsByLoginAsync(login.ToUpperInvariant()));
        var credentials = await repository.FindCredentialsByLoginAsync(login);
        Assert.NotNull(credentials);
        Assert.True(Hasher.Verify("secret123", credentials!.PasswordHash));
        Assert.False(Hasher.Verify("secret124", credentials.PasswordHash));

        // Пароль в БД хранится только в виде PBKDF2-хеша.
        await using var connection = await _fixture.DataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            "SELECT password_hash FROM accounts WHERE lower(email) = lower(@email)",
            connection);
        command.Parameters.AddWithValue("email", email);
        var stored = (string)(await command.ExecuteScalarAsync())!;

        Assert.StartsWith("pbkdf2-sha256$", stored, StringComparison.Ordinal);
        Assert.DoesNotContain("secret123", stored, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RegisterAsync_WithDuplicateEmail_ThrowsConflictFromUniqueViolation()
    {
        PostgresSkip.Require();
        var repository = CreateRepository();

        await Assert.ThrowsAsync<ConflictException>(
            () => repository.RegisterAsync(
                $"second{Guid.NewGuid():N}"[..20],
                "Второй",
                "demo@gametrack.app",
                Hasher.Hash("password456"),
                GameTrack.Domain.Enums.UserRole.User));
    }

    [Theory]
    [InlineData("A", "valid@gametrack.app")]
    [InlineData("Новый Игрок", "bad")]
    public async Task RegisterAsync_WithInvalidData_ThrowsArgumentException(
        string name,
        string email)
    {
        PostgresSkip.Require();

        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => CreateRepository().RegisterAsync(
                "validlogin",
                name,
                email,
                Hasher.Hash("password123"),
                GameTrack.Domain.Enums.UserRole.User));
    }

    [Fact]
    public async Task FindByIdAsync_ResolvesSeededAccount()
    {
        PostgresSkip.Require();
        var repository = CreateRepository();

        var account = await repository.FindByIdAsync(
            AccountIdMap.ToPublicId(AccountIdMap.DemoLogin));

        Assert.NotNull(account);
        Assert.Equal(AccountIdMap.DemoUserId, account!.Id);
        Assert.Equal(AccountIdMap.DemoLogin, account.Login);
        Assert.Null(await repository.FindByIdAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task FindByLoginAsync_ResolvesSeededAccount()
    {
        PostgresSkip.Require();
        var repository = CreateRepository();

        var account = await repository.FindByLoginAsync("DEMO");

        Assert.NotNull(account);
        Assert.Equal("demo@gametrack.app", account!.Email);
    }

    [Fact]
    public async Task ListAndChangeRole_WorkWithRoles()
    {
        PostgresSkip.Require();
        var repository = CreateRepository();
        var email = $"role-{Guid.NewGuid():N}@gametrack.app";
        var created = await repository.RegisterAsync(
            $"role{Guid.NewGuid():N}"[..20],
            "Роль Тест",
            email,
            Hasher.Hash("password123"),
            GameTrack.Domain.Enums.UserRole.User);

        var page = await repository.ListAsync(1, 100);
        Assert.Contains(page.Items, item => item.Id == created.Id);

        var adminsBefore = await repository.CountByRoleAsync(GameTrack.Domain.Enums.UserRole.Admin);
        var promoted = await repository.ChangeRoleAsync(
            created.Id,
            GameTrack.Domain.Enums.UserRole.Admin);

        Assert.Equal(GameTrack.Domain.Enums.UserRole.Admin, promoted.Role);
        Assert.Equal(
            adminsBefore + 1,
            await repository.CountByRoleAsync(GameTrack.Domain.Enums.UserRole.Admin));
    }

    [Fact]
    public async Task FindCredentialsByLoginAsync_WithUnknownLogin_ReturnsNull()
    {
        PostgresSkip.Require();

        Assert.Null(await CreateRepository().FindCredentialsByLoginAsync("unknown-login"));
    }

    [Fact]
    public async Task RegisterAsync_WithDuplicateLogin_ThrowsConflict()
    {
        PostgresSkip.Require();

        var exception = await Assert.ThrowsAsync<ConflictException>(
            () => CreateRepository().RegisterAsync(
                "demo",
                "Дубль",
                $"dup-{Guid.NewGuid():N}@gametrack.app",
                Hasher.Hash("password123"),
                GameTrack.Domain.Enums.UserRole.User));

        Assert.Equal(AuthTexts.DuplicateLogin, exception.Message);
    }

    [Fact]
    public async Task AccountQueries_AreParameterizedAgainstSqlInjection()
    {
        PostgresSkip.Require();
        var repository = CreateRepository();

        // Инъекция попала бы в WHERE как значение: строка не находится.
        // Пробелов в payload нет — иначе строка не проходит Guard.Email
        // и до параметризованного SQL дело не доходит.
        var account = await repository.FindAsync("demo@gametrack.app'OR'1'='1");

        Assert.Null(account);
    }
}

/// <summary>Интеграционные тесты SQL-репозитория профиля.</summary>
[Collection(PostgresCollection.Name)]
public sealed class NpgsqlUserProfileRepositoryTests
{
    private readonly PostgresFixture _fixture;

    public NpgsqlUserProfileRepositoryTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    /// <summary>Создаёт пользователя; без доступной БД тест завершается как пропущенный.</summary>
    private async Task<UserContext> RequireUserAsync(string login, string email, string displayName)
    {
        PostgresSkip.Require();
        return await _fixture.CreateUserAsync(login, email, displayName);
    }

    [Fact]
    public async Task GetAsync_ReturnsDemoProfileFromAccountsAndUserProfiles()
    {
        PostgresSkip.Require();
        var repository = new NpgsqlUserProfileRepository(_fixture.DataSource);

        var profile = await repository.GetAsync(PostgresFixture.DemoUser);

        Assert.NotNull(profile);
        Assert.Equal(AccountIdMap.DemoUserId, profile!.Id);
        Assert.Equal("Алексей Игрок", profile.Name);
        Assert.Equal("demo@gametrack.app", profile.Email);
        Assert.Equal("images/avatar.svg", profile.AvatarUrl);
    }

    [Fact]
    public async Task GetAsync_ForUnknownUser_ReturnsNull()
    {
        PostgresSkip.Require();
        var repository = new NpgsqlUserProfileRepository(_fixture.DataSource);

        var profile = await repository.GetAsync(new UserContext(Guid.NewGuid(), "nobody"));

        Assert.Null(profile);
    }

    [Fact]
    public async Task UpdateAsync_ChangesNameAvatarAndEmailTogether()
    {
        PostgresSkip.Require();
        var user = await RequireUserAsync(
            $"profile-{Guid.NewGuid():N}"[..20],
            $"profile-{Guid.NewGuid():N}@gametrack.app",
            "Старое Имя");

        var repository = new NpgsqlUserProfileRepository(_fixture.DataSource);
        var profile = await repository.GetAsync(user);
        Assert.NotNull(profile);

        var newEmail = $"updated-{Guid.NewGuid():N}@gametrack.app";
        profile!.Update(new ProfileDraft("Новое Имя", newEmail, "images/new-avatar.svg"));

        var updated = await repository.UpdateAsync(user, profile);

        Assert.Equal("Новое Имя", updated.Name);
        Assert.Equal(newEmail, updated.Email);
        Assert.Equal("images/new-avatar.svg", updated.AvatarUrl);

        var reread = await repository.GetAsync(user);
        Assert.Equal("Новое Имя", reread!.Name);
        Assert.Equal(newEmail, reread.Email);
    }

    [Fact]
    public async Task UpdateAsync_WithForeignContext_ThrowsNotFound()
    {
        PostgresSkip.Require();
        var foreignUser = new UserContext(Guid.NewGuid(), $"nobody-{Guid.NewGuid():N}"[..20]);
        var repository = new NpgsqlUserProfileRepository(_fixture.DataSource);
        var profile = await repository.GetAsync(PostgresFixture.DemoUser);

        await Assert.ThrowsAsync<NotFoundException>(
            () => repository.UpdateAsync(foreignUser, profile!));
    }

    [Fact]
    public async Task CreateAsync_CreatesProfileForRegisteredAccount()
    {
        PostgresSkip.Require();
        var accounts = new NpgsqlAccountRepository(_fixture.DataSource);
        var email = $"created-{Guid.NewGuid():N}@gametrack.app";
        var account = await accounts.RegisterAsync(
            $"fresh{Guid.NewGuid():N}"[..20],
            "Свежий Профиль",
            email,
            NpgsqlAccountRepositoryTests.Hasher.Hash("password123"),
            GameTrack.Domain.Enums.UserRole.User);

        var repository = new NpgsqlUserProfileRepository(_fixture.DataSource);

        await repository.CreateAsync(
            GameTrack.Domain.Entities.UserProfile.Restore(
                account.Id,
                "Свежий Профиль",
                email,
                "images/avatar.svg",
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow));

        var profile = await repository.GetAsync(new UserContext(account.Id, account.Login));        Assert.NotNull(profile);
        Assert.Equal("Свежий Профиль", profile!.Name);
        Assert.Equal(email, profile.Email);
    }

    [Fact]
    public async Task UpdateAsync_WithDuplicateEmail_ThrowsConflict()
    {
        PostgresSkip.Require();
        var user = await RequireUserAsync(
            $"dup-{Guid.NewGuid():N}"[..20],
            $"dup-{Guid.NewGuid():N}@gametrack.app",
            "Дубль");

        var repository = new NpgsqlUserProfileRepository(_fixture.DataSource);
        var profile = await repository.GetAsync(user);
        profile!.Update(new ProfileDraft("Дубль", "demo@gametrack.app", null));

        await Assert.ThrowsAsync<ConflictException>(() => repository.UpdateAsync(user, profile));
    }
}
