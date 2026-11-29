using System.Text.RegularExpressions;
using GameTrack.Domain.Common;
using GameTrack.Domain.Entities;
using GameTrack.Domain.Enums;
using GameTrack.Domain.Models;
using GameTrack.Domain.Repositories;

namespace GameTrack.Domain.Services;

/// <summary>
/// Регистрация, вход, refresh, выход и управление ролями.
///
/// Регистрация (по эталону PR #6) — фиксированный порядок:
///  1. все поля проверяются сразу, ошибки возвращаются пакетом (400);
///  2. занятый логин (без учёта регистра) — 409, проверяется раньше email;
///  3. занятый email — 409;
///  4. роль всегда <see cref="UserRole.User"/>, пароль хешируется, создаётся профиль,
///     выдаётся сессия.
///
/// Вход: ровно одна проверка пароля — по хешу найденного аккаунта либо по эталону,
/// если логин не найден; текст ошибки одинаков для неверного логина и пароля.
/// </summary>
public sealed partial class AuthService
{
    public const string FullNameField = "fullName";
    public const string LoginField = "login";
    public const string EmailField = "email";
    public const string PasswordField = "password";
    public const string RepeatPasswordField = "repeatPassword";

    public const int PasswordMinLength = 8;
    public const int PasswordMaxLength = 128;

    /// <summary>Аватар по умолчанию для новых профилей.</summary>
    private const string DefaultAvatarUrl = "images/avatar.svg";

    /// <summary>
    /// Пустой пароль хешер отклоняет без вычислений, а проверка должна стоить
    /// одинаково во всех ветках — поэтому подставляется заведомо неверная строка.
    /// </summary>
    private const string EmptyPasswordStandIn = " ";

    private readonly IUserProfileRepository _profiles;
    private readonly IAccountRepository _accounts;
    private readonly IRefreshTokenRepository _refreshTokens;
    private readonly IPasswordHasher _passwords;
    private readonly IAuthTokenService _tokens;
    private readonly TimeProvider _timeProvider;

    public AuthService(
        IUserProfileRepository profiles,
        IAccountRepository accounts,
        IRefreshTokenRepository refreshTokens,
        IPasswordHasher passwords,
        IAuthTokenService tokens,
        TimeProvider? timeProvider = null)
    {
        _profiles = Guard.NotNull(profiles, nameof(profiles));
        _accounts = Guard.NotNull(accounts, nameof(accounts));
        _refreshTokens = Guard.NotNull(refreshTokens, nameof(refreshTokens));
        _passwords = Guard.NotNull(passwords, nameof(passwords));
        _tokens = Guard.NotNull(tokens, nameof(tokens));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Создаёт аккаунт с ролью user и сразу возвращает сессию.</summary>
    public async Task<AuthSession> RegisterAsync(
        RegisterDraft draft,
        CancellationToken cancellationToken = default)
    {
        Guard.NotNull(draft, nameof(draft));

        var fullName = draft.FullName?.Trim() ?? string.Empty;
        var login = draft.Login?.Trim() ?? string.Empty;
        var email = draft.Email?.Trim() ?? string.Empty;
        // Пароль — сырая строка без трима.
        var password = draft.Password ?? string.Empty;
        var repeatPassword = draft.RepeatPassword ?? string.Empty;

        var errors = new Dictionary<string, string[]>();
        Collect(errors, FullNameField, ValidateFullName(fullName));
        Collect(errors, LoginField, ValidateLogin(login));
        Collect(errors, EmailField, ValidateEmail(email));
        Collect(errors, PasswordField, ValidatePassword(password));
        Collect(errors, RepeatPasswordField, ValidateRepeatPassword(password, repeatPassword));
        if (errors.Count > 0)
        {
            throw new ValidationException(AuthTexts.InvalidData, errors);
        }

        if (await _accounts.ExistsByLoginAsync(login, cancellationToken))
        {
            throw new ConflictException(AuthTexts.DuplicateLogin);
        }

        var normalizedEmail = email.ToLowerInvariant();
        if (await _accounts.ExistsAsync(normalizedEmail, cancellationToken))
        {
            throw new ConflictException(AuthTexts.DuplicateEmail);
        }

        var account = await _accounts.RegisterAsync(
            login,
            fullName,
            normalizedEmail,
            _passwords.Hash(password),
            UserRole.User,
            cancellationToken);

        await CreateProfileAsync(account, cancellationToken);

        return await IssueSessionAsync(account, cancellationToken);
    }

    /// <summary>Вход по логину и паролю. Любой отказ — 401 с одним и тем же текстом.</summary>
    public async Task<AuthSession> LoginAsync(
        string? login,
        string? password,
        CancellationToken cancellationToken = default)
    {
        var lookupLogin = login?.Trim() ?? string.Empty;
        var candidate = string.IsNullOrEmpty(password) ? EmptyPasswordStandIn : password;

        var credentials = lookupLogin.Length is >= 1 and <= 50
            ? await _accounts.FindCredentialsByLoginAsync(lookupLogin, cancellationToken)
            : null;

        // Ровно одна проверка пароля в любой ветке.
        var authenticated = credentials is not null
            ? _passwords.Verify(candidate, credentials.PasswordHash)
            : _passwords.VerifyReference(candidate);

        if (credentials is null || !authenticated)
        {
            throw new UnauthorizedException(AuthTexts.InvalidCredentials);
        }

        return await IssueSessionAsync(credentials.Account, cancellationToken);
    }

    /// <summary>
    /// Новый access-токен по живому refresh-токену. Refresh не ротируется
    /// (как в эталоне): отсутствует/неизвестен/отозван/истёк — 401.
    /// </summary>
    public async Task<string> RefreshAsync(
        string? refreshToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            throw new UnauthorizedException(AuthTexts.Unauthorized);
        }

        var state = await _refreshTokens.FindByHashAsync(
                        _tokens.HashRefreshToken(refreshToken),
                        cancellationToken)
                    ?? throw new UnauthorizedException(AuthTexts.Unauthorized);

        if (state.RevokedAt is not null || state.ExpiresAt <= _timeProvider.GetUtcNow())
        {
            throw new UnauthorizedException(AuthTexts.Unauthorized);
        }

        // Роль и логин берутся из БД на момент refresh, а не из старого токена.
        return _tokens.CreateAccessToken(state.Account);
    }

    /// <summary>Отзывает предъявленный refresh-токен. Повторный вызов безопасен.</summary>
    public async Task LogoutAsync(
        string? refreshToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return;
        }

        var hash = _tokens.HashRefreshToken(refreshToken);
        _ = await _refreshTokens.TryRevokeAsync(hash, replacedByHash: null, cancellationToken);
    }

    /// <summary>Текущий аккаунт по логину из claims; удалённый аккаунт — 401.</summary>
    public async Task<UserAccount> GetByLoginAsync(
        string? login,
        CancellationToken cancellationToken = default)
    {
        var normalizedLogin = Guard.NotBlank(login, nameof(login), 1, 50);
        return await _accounts.FindByLoginAsync(normalizedLogin, cancellationToken)
               ?? throw new UnauthorizedException(AuthTexts.Unauthorized);
    }

    public Task<PagedResult<UserAccount>> ListAccountsAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        Guard.Page(page);
        Guard.PageSize(pageSize, 100);
        return _accounts.ListAsync(page, pageSize, cancellationToken);
    }

    public async Task<UserAccount> ChangeRoleAsync(
        Guid currentUserId,
        Guid targetUserId,
        UserRole role,
        CancellationToken cancellationToken = default)
    {
        Guard.Id(currentUserId, nameof(currentUserId));
        Guard.Id(targetUserId, nameof(targetUserId));

        var target = await _accounts.FindByIdAsync(targetUserId, cancellationToken)
                     ?? throw new NotFoundException("Аккаунт не найден.");

        if (target.Id == currentUserId && role == UserRole.User)
        {
            throw new ConflictException("Нельзя снять роль администратора с самого себя.");
        }

        if (target.Role == UserRole.Admin && role == UserRole.User)
        {
            var admins = await _accounts.CountByRoleAsync(UserRole.Admin, cancellationToken);
            if (admins <= 1)
            {
                throw new ConflictException("Нельзя снять роль с последнего администратора.");
            }
        }

        return await _accounts.ChangeRoleAsync(targetUserId, role, cancellationToken);
    }

    // ------------------------------------------------------------------
    // Правила полей регистрации (зеркало валидаторов формы на клиенте)
    // ------------------------------------------------------------------

    public static IReadOnlyList<string> ValidateFullName(string fullName)
    {
        if (fullName.Length == 0)
        {
            return [AuthTexts.Required];
        }

        return fullName.Length is < 2 or > 100 ? [AuthTexts.FullNameLength] : [];
    }

    public static IReadOnlyList<string> ValidateLogin(string login)
    {
        if (login.Length == 0)
        {
            return [AuthTexts.Required];
        }

        var errors = new List<string>();
        if (login.Length is < 3 or > 50)
        {
            errors.Add(AuthTexts.LoginLength);
        }

        if (!LoginCharset().IsMatch(login))
        {
            errors.Add(AuthTexts.LoginCharset);
        }

        return errors;
    }

    public static IReadOnlyList<string> ValidateEmail(string email)
    {
        if (email.Length == 0)
        {
            return [AuthTexts.Required];
        }

        return email.Length > 254 || !Guard.IsValidEmail(email) ? [AuthTexts.EmailFormat] : [];
    }

    public static IReadOnlyList<string> ValidatePassword(string password)
    {
        if (password.Trim().Length == 0)
        {
            return [AuthTexts.Required];
        }

        if (password.Length is < PasswordMinLength or > PasswordMaxLength)
        {
            return [AuthTexts.PasswordLength];
        }

        return !password.Any(char.IsLetter) || !password.Any(char.IsDigit)
            ? [AuthTexts.PasswordComposition]
            : [];
    }

    public static IReadOnlyList<string> ValidateRepeatPassword(string password, string repeat)
    {
        if (repeat.Trim().Length == 0)
        {
            return [AuthTexts.Required];
        }

        return string.Equals(password, repeat, StringComparison.Ordinal) ? [] : [AuthTexts.PasswordMismatch];
    }

    [GeneratedRegex("^[A-Za-z0-9._-]+$")]
    private static partial Regex LoginCharset();

    private static void Collect(Dictionary<string, string[]> errors, string field, IReadOnlyList<string> texts)
    {
        if (texts.Count > 0)
        {
            errors[field] = [.. texts];
        }
    }

    private async Task<AuthSession> IssueSessionAsync(
        UserAccount account,
        CancellationToken cancellationToken)
    {
        var grant = _tokens.CreateRefreshToken();
        await _refreshTokens.AddAsync(account.StorageId, grant, cancellationToken);

        return new AuthSession(
            account,
            _tokens.CreateAccessToken(account),
            grant.Value,
            grant.ExpiresAt);
    }

    /// <summary>Отдельный профиль для каждого нового аккаунта.</summary>
    private async Task CreateProfileAsync(
        UserAccount account,
        CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        var profile = UserProfile.Restore(
            account.Id,
            account.Name,
            account.Email,
            DefaultAvatarUrl,
            now,
            now);

        await _profiles.CreateAsync(profile, cancellationToken);
    }
}
