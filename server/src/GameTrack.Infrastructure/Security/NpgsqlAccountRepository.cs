using GameTrack.Domain.Common;
using GameTrack.Domain.Enums;
using GameTrack.Domain.Models;
using GameTrack.Domain.Repositories;
using GameTrack.Infrastructure.Persistence;
using Npgsql;

namespace GameTrack.Infrastructure.Security;

/// <summary>
/// Хранилище аккаунтов на чистом SQL (Npgsql, без ORM и Dapper).
///
/// Правила, которые соблюдает реализация:
///   * только параметризованные запросы — значения в SQL не конкатенируются;
///   * никаких SELECT *: столбцы перечислены явно;
///   * соединение берётся у <see cref="NpgsqlDataSource"/> и освобождается
///     через <c>await using</c>;
///   * нарушение уникальности (SQLSTATE 23505) превращается в доменный
///     <see cref="ConflictException"/>;
///   * публичный Guid вычисляется из логина через <see cref="AccountIdMap"/>,
///     а внутренний bigint (accounts.id) остаётся в <see cref="UserAccount.StorageId"/>.
/// </summary>
public sealed class NpgsqlAccountRepository : IAccountRepository
{
    /// <summary>
    /// Oдин запрос на аккаунт. Имя пользователя хранится в user_profiles,
    /// поэтому подтягивается LEFT JOIN-ом: профиль мог появиться не сразу.
    /// </summary>
    private const string SelectAccountByEmailSql =
        """
        SELECT a.id, a.login, a.email, a.role, a.created_at,
               COALESCE(p.display_name, a.login) AS display_name
        FROM accounts a
        LEFT JOIN user_profiles p ON p.account_id = a.id
        WHERE lower(a.email) = @email
        """;

    private const string SelectAccountByLoginSql =
        """
        SELECT a.id, a.login, a.email, a.role, a.created_at,
               COALESCE(p.display_name, a.login) AS display_name
        FROM accounts a
        LEFT JOIN user_profiles p ON p.account_id = a.id
        WHERE lower(a.login) = @login
        """;

    /// <summary>Аккаунт вместе с хешем пароля — только для проверки входа.</summary>
    private const string CredentialsByLoginSql =
        """
        SELECT a.id, a.login, a.email, a.role, a.created_at, a.password_hash,
               COALESCE(p.display_name, a.login) AS display_name
        FROM accounts a
        LEFT JOIN user_profiles p ON p.account_id = a.id
        WHERE lower(a.login) = @login
        """;

    private const string ExistsByLoginSql =
        """
        SELECT count(*)
        FROM accounts a
        WHERE lower(a.login) = @login
        """;

    private const string ExistsSql =
        """
        SELECT count(*)
        FROM accounts a
        WHERE lower(a.email) = @email
        """;

    /// <summary>
    /// Кандидаты в аккаунты по длине логина, закодированной в публичном Guid.
    /// Индекс ix_accounts_login_length сужает выборку до нескольких строк,
    /// после чего вызывающая сторона сверяет Guid точно.
    /// </summary>
    private const string SelectAccountsByLoginLengthSql =
        """
        SELECT a.id, a.login, a.email, a.role, a.created_at,
               COALESCE(p.display_name, a.login) AS display_name
        FROM accounts a
        LEFT JOIN user_profiles p ON p.account_id = a.id
        WHERE length(lower(a.login)) = @login_length
        """;

    private const string InsertAccountSql =
        """
        INSERT INTO accounts (login, email, password_hash, role, created_at)
        VALUES (@login, @email, @password_hash, @role, @created_at)
        RETURNING id, login, email, role, created_at
        """;

    private const string ListAccountsSql =
        """
        SELECT a.id, a.login, a.email, a.role, a.created_at,
               COALESCE(p.display_name, a.login) AS display_name
        FROM accounts a
        LEFT JOIN user_profiles p ON p.account_id = a.id
        ORDER BY a.id
        LIMIT @limit OFFSET @offset
        """;

    private const string CountAccountsSql = "SELECT count(*) FROM accounts";

    private const string CountByRoleSql =
        """
        SELECT count(*)
        FROM accounts a
        WHERE a.role = @role
        """;

    private const string UpdateRoleSql =
        """
        UPDATE accounts a
        SET role = @role
        WHERE a.id = @id
        RETURNING a.id, a.login, a.email, a.role, a.created_at,
                  COALESCE((SELECT p.display_name FROM user_profiles p WHERE p.account_id = a.id), a.login) AS display_name
        """;

    private readonly NpgsqlDataSource _dataSource;

    public NpgsqlAccountRepository(NpgsqlDataSource dataSource)
    {
        _dataSource = Guard.NotNull(dataSource, nameof(dataSource));
    }

    public async Task<bool> ExistsAsync(string email, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = Guard.Email(email, nameof(email));

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);

        var count = await ExecuteScalarAsync(
            connection,
            transaction: null,
            ExistsSql,
            cancellationToken,
            ("email", normalizedEmail));

        return Convert.ToInt64(count) > 0;
    }

    public async Task<UserAccount?> FindAsync(string email, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = Guard.Email(email, nameof(email));

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);

        await using var command = new NpgsqlCommand(SelectAccountByEmailSql, connection);
        command.Parameters.AddWithValue("email", normalizedEmail);

        var accounts = await ReadAccountsAsync(command, cancellationToken);
        return accounts.FirstOrDefault();
    }

    public async Task<UserAccount?> FindByLoginAsync(
        string login,
        CancellationToken cancellationToken = default)
    {
        var normalizedLogin = Guard.NotBlank(login, nameof(login), 1, 50);

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);

        await using var command = new NpgsqlCommand(SelectAccountByLoginSql, connection);
        command.Parameters.AddWithValue("login", normalizedLogin.ToLowerInvariant());

        var accounts = await ReadAccountsAsync(command, cancellationToken);
        return accounts.FirstOrDefault();
    }

    /// <summary>
    /// Поиск по публичному Guid: выбираются аккаунты той же длины логина
    /// (параметризованный запрос, индекс ix_accounts_login_length),
    /// затем точное совпадение проверяется вычислением Guid.
    /// </summary>
    public async Task<UserAccount?> FindByIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        Guard.Id(userId, nameof(userId));

        var loginLength = AccountIdMap.GetLoginLength(userId);
        if (loginLength is < 1 or > 50)
        {
            return null;
        }

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);

        await using var command = new NpgsqlCommand(SelectAccountsByLoginLengthSql, connection);
        command.Parameters.AddWithValue("login_length", loginLength);

        var accounts = await ReadAccountsAsync(command, cancellationToken);
        return accounts.FirstOrDefault(account => account.Id == userId);
    }

    public async Task<bool> ExistsByLoginAsync(string login, CancellationToken cancellationToken = default)
    {
        var normalizedLogin = Guard.NotBlank(login, nameof(login), 1, 50).ToLowerInvariant();

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);

        var count = await ExecuteScalarAsync(
            connection,
            transaction: null,
            ExistsByLoginSql,
            cancellationToken,
            ("login", normalizedLogin));

        return Convert.ToInt64(count) > 0;
    }

    /// <summary>
    /// Аккаунт и хеш пароля по логину. Пароль здесь не проверяется — это делает
    /// AuthService через IPasswordHasher (одинаковая стоимость для любого логина).
    /// </summary>
    public async Task<AccountCredentials?> FindCredentialsByLoginAsync(
        string login,
        CancellationToken cancellationToken = default)
    {
        var normalizedLogin = Guard.NotBlank(login, nameof(login), 1, 50).ToLowerInvariant();

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);

        await using var command = new NpgsqlCommand(CredentialsByLoginSql, connection);
        command.Parameters.AddWithValue("login", normalizedLogin);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var storedHash = reader.GetString(reader.GetOrdinal("password_hash"));
        return new AccountCredentials(MapAccount(reader), storedHash);
    }

    public async Task<UserAccount> RegisterAsync(
        string login,
        string name,
        string email,
        string passwordHash,
        UserRole role,
        CancellationToken cancellationToken = default)
    {
        var validLogin = Guard.NotBlank(login, nameof(login), 3, 50);
        var validName = Guard.NotBlank(name, nameof(name), 2, 100);
        var normalizedEmail = Guard.Email(email, nameof(email));
        var validHash = Guard.NotBlank(passwordHash, nameof(passwordHash), 1, 255);
        var createdAt = Normalize(DateTimeOffset.UtcNow);

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);

        try
        {
            await using var command = new NpgsqlCommand(InsertAccountSql, connection);
            command.Parameters.AddWithValue("login", validLogin);
            command.Parameters.AddWithValue("email", normalizedEmail);
            command.Parameters.AddWithValue("password_hash", validHash);
            command.Parameters.AddWithValue("role", role.ToApiValue());
            command.Parameters.AddWithValue("created_at", createdAt);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);

            var storageId = reader.GetInt64(reader.GetOrdinal("id"));
            var savedLogin = reader.GetString(reader.GetOrdinal("login"));
            var savedRole = UserRoleExtensions.Parse(reader.GetString(reader.GetOrdinal("role")));
            var savedCreatedAt = reader.GetFieldValue<DateTime>(reader.GetOrdinal("created_at"));

            return new UserAccount(
                AccountIdMap.ToPublicId(savedLogin),
                validName,
                normalizedEmail,
                savedLogin,
                savedRole)
            {
                StorageId = storageId,
                CreatedAt = savedCreatedAt
            };
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            // Гонка двух регистраций: порядок как в эталоне — сначала логин, потом email.
            if (IsLoginConflict(exception))
            {
                throw new ConflictException(AuthTexts.DuplicateLogin);
            }

            if (IsEmailConflict(exception))
            {
                throw new ConflictException(AuthTexts.DuplicateEmail);
            }

            throw new ConflictException("Аккаунт с такими данными уже существует.");
        }
    }

    public async Task<PagedResult<UserAccount>> ListAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var validPage = Guard.Page(page);
        var validPageSize = Guard.PageSize(pageSize, 100);
        var offset = (validPage - 1) * validPageSize;

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);

        var totalCount = Convert.ToInt32(await ExecuteScalarAsync(
            connection,
            transaction: null,
            CountAccountsSql,
            cancellationToken));

        await using var command = new NpgsqlCommand(ListAccountsSql, connection);
        command.Parameters.AddWithValue("limit", validPageSize);
        command.Parameters.AddWithValue("offset", offset);

        var accounts = await ReadAccountsAsync(command, cancellationToken);

        return new PagedResult<UserAccount>(accounts, validPage, validPageSize, totalCount);
    }

    public async Task<int> CountByRoleAsync(
        UserRole role,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);

        var count = await ExecuteScalarAsync(
            connection,
            transaction: null,
            CountByRoleSql,
            cancellationToken,
            ("role", role.ToApiValue()));

        return Convert.ToInt32(count);
    }

    public async Task<UserAccount> ChangeRoleAsync(
        Guid userId,
        UserRole role,
        CancellationToken cancellationToken = default)
    {
        var current = await FindByIdAsync(userId, cancellationToken)
                      ?? throw new NotFoundException("Аккаунт не найден.");

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);

        await using var command = new NpgsqlCommand(UpdateRoleSql, connection);
        command.Parameters.AddWithValue("role", role.ToApiValue());
        command.Parameters.AddWithValue("id", current.StorageId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new NotFoundException("Аккаунт не найден.");
        }

        return MapAccount(reader);
    }

    private static bool IsEmailConflict(PostgresException exception)
        => exception.ConstraintName is "accounts_email_key";

    private static bool IsLoginConflict(PostgresException exception)
        => exception.ConstraintName is "accounts_login_key";

    /// <summary>Чтение строк и отображение в доменную модель единым проходом ридера.</summary>
    private static async Task<List<UserAccount>> ReadAccountsAsync(
        NpgsqlCommand command,
        CancellationToken cancellationToken)
    {
        var accounts = new List<UserAccount>();

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            accounts.Add(MapAccount(reader));
        }

        return accounts;
    }

    /// <summary>Отображение строки accounts (+ display_name) в доменную модель.</summary>
    private static UserAccount MapAccount(NpgsqlDataReader reader)
    {
        var storageId = reader.GetInt64(reader.GetOrdinal("id"));
        var login = reader.GetString(reader.GetOrdinal("login"));
        var email = reader.GetString(reader.GetOrdinal("email"));
        var role = UserRoleExtensions.Parse(reader.GetString(reader.GetOrdinal("role")));
        var createdAt = reader.GetFieldValue<DateTime>(reader.GetOrdinal("created_at"));
        var displayName = reader.GetString(reader.GetOrdinal("display_name"));

        return new UserAccount(
            AccountIdMap.ToPublicId(login),
            displayName,
            email,
            login,
            role)
        {
            StorageId = storageId,
            CreatedAt = createdAt
        };
    }

    /// <summary>PostgreSQL хранит timestamptz в UTC — приводим явно.</summary>
    private static DateTime Normalize(DateTimeOffset value) => value.UtcDateTime;

    /// <summary>
    /// Единая точка выполнения скалярных запросов: параметры передаются
    /// кортежами, конкатенации значений в SQL нет.
    /// </summary>
    private static async Task<object?> ExecuteScalarAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return await command.ExecuteScalarAsync(cancellationToken);
    }
}
