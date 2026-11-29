using System.Security.Cryptography;
using GameTrack.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace GameTrack.Api.Auth;

/// <summary>
/// Регистрация аутентификации и авторизации (по эталону PR #6):
///  * настройки <c>Auth:*</c>; в Development без <c>Auth__JwtKey</c> — случайный
///    ключ на время жизни процесса (значение не логируется), в остальных
///    окружениях отсутствие ключа валит старт;
///  * собственная схема по cookie access_token — схема по умолчанию;
///  * политика <see cref="AuthConstants.AdminPolicy"/> (роль admin);
///  * fallback-политика «только аутентифицированные» — страховка на случай
///    забытого атрибута: такой метод ответит 401, а не окажется открытым;
///  * лимитеры регистрации и неудачных входов.
/// </summary>
public static class AuthSetup
{
    private const int EphemeralJwtKeyBytes = 64;

    public static IServiceCollection AddGameTrackAuth(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var isDevelopment = environment.IsDevelopment();

        services.AddOptions<AuthOptions>()
            .Bind(configuration.GetSection(AuthOptions.SectionName))
            .PostConfigure<ILoggerFactory>((options, loggerFactory) =>
            {
                if (!isDevelopment || !string.IsNullOrWhiteSpace(options.JwtKey))
                {
                    return;
                }

                options.JwtKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(EphemeralJwtKeyBytes));
                loggerFactory.CreateLogger("GameTrack.Auth").LogWarning(
                    "Переменная {Variable} не задана; в Development JWT подписывается случайным ключом, "
                    + "который меняется при каждом старте (после перезапуска нужен повторный вход).",
                    AuthOptions.JwtKeyVariable);
            })
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<AuthOptions>, AuthOptionsValidator>();

        services.AddAuthentication(AuthConstants.Scheme)
            .AddScheme<AuthenticationSchemeOptions, CookieAuthenticationHandler>(
                AuthConstants.Scheme,
                _ => { });

        services.AddAuthorization(options =>
        {
            options.FallbackPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .Build();

            options.AddPolicy(AuthConstants.AdminPolicy, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(AuthConstants.AdminRole));
        });

        services.AddScoped<AuthCookieService>();
        services.AddSingleton<RegisterLimiter>();
        services.AddSingleton<LoginFailureLimiter>();

        return services;
    }

    /// <summary>Подробные тексты ошибок конфигурации при старте.</summary>
    private sealed class AuthOptionsValidator : IValidateOptions<AuthOptions>
    {
        public ValidateOptionsResult Validate(string? name, AuthOptions options)
        {
            var errors = options.Validate();
            return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
        }
    }
}
