using System.Text;

namespace GameTrack.Infrastructure.Security;

/// <summary>
/// Настройки аутентификации (секция <c>Auth</c>, переменные <c>Auth__*</c>).
/// Ключ JWT в репозитории не хранится: в Development без явного
/// <c>Auth__JwtKey</c> при каждом старте генерируется случайный ключ,
/// в остальных окружениях ключ обязателен (не короче 32 байт).
/// </summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public const string JwtKeyVariable = "Auth__JwtKey";

    /// <summary>Минимальная длина ключа HS256, байт.</summary>
    public const int JwtKeyMinBytes = 32;

    /// <summary>Итерации PBKDF2 по умолчанию для новых хешей.</summary>
    public const int DefaultPbkdf2Iterations = 210_000;

    /// <summary>Верхняя граница итераций (защита от мусорной конфигурации и хешей).</summary>
    public const int MaxPbkdf2Iterations = 10_000_000;

    public string JwtKey { get; set; } = string.Empty;

    public string Issuer { get; set; } = "GameTrack";

    public string Audience { get; set; } = "GameTrack.Client";

    public int AccessTtlMinutes { get; set; } = 15;

    public int RefreshTtlDays { get; set; } = 7;

    /// <summary>Число итераций PBKDF2-HMAC-SHA256 для НОВЫХ хешей; проверка читает итерации из хеша.</summary>
    public int Pbkdf2Iterations { get; set; } = DefaultPbkdf2Iterations;

    /// <summary>Список нарушений конфигурации; пустой — настройки корректны.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(JwtKey) || Encoding.UTF8.GetByteCount(JwtKey) < JwtKeyMinBytes)
        {
            errors.Add(
                $"{JwtKeyVariable} не задан или короче {JwtKeyMinBytes} байт. " +
                "Задайте ключ через dotnet user-secrets или переменную окружения.");
        }

        if (string.IsNullOrWhiteSpace(Issuer) || string.IsNullOrWhiteSpace(Audience))
        {
            errors.Add("Auth:Issuer и Auth:Audience обязательны.");
        }

        if (AccessTtlMinutes is < 1 or > 1440)
        {
            errors.Add("Auth:AccessTtlMinutes должен быть от 1 до 1440.");
        }

        if (RefreshTtlDays is < 1 or > 365)
        {
            errors.Add("Auth:RefreshTtlDays должен быть от 1 до 365.");
        }

        if (Pbkdf2Iterations is < 1 or > MaxPbkdf2Iterations)
        {
            errors.Add("Auth:Pbkdf2Iterations должен быть от 1 до 10 000 000.");
        }

        return errors;
    }
}
