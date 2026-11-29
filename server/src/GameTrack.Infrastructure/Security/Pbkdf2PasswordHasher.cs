using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using GameTrack.Domain.Services;
using Microsoft.Extensions.Options;

namespace GameTrack.Infrastructure.Security;

/// <summary>
/// Хеширование паролей PBKDF2-HMAC-SHA256 (Rfc2898DeriveBytes).
///
/// В БД <c>accounts.password_hash</c> — одна строка, поэтому соль, число
/// итераций и хеш хранятся вместе:
/// <code>pbkdf2-sha256$&lt;итерации&gt;$&lt;соль base64&gt;$&lt;хеш base64&gt;</code>
/// Итерации новых хешей — <c>Auth:Pbkdf2Iterations</c>; проверка читает их
/// из самого хеша, поэтому смена настройки не ломает старые пароли (сид).
///
/// Сравнение — за постоянное время. Битый хеш и пароль длиннее 128 символов
/// отклоняются сразу, без вычислений. Эталонный хеш создаётся один раз при
/// старте и нужен ветке «логин не найден» (<see cref="VerifyReference"/>).
/// </summary>
public sealed class Pbkdf2PasswordHasher : IPasswordHasher
{
    public const string AlgorithmMarker = "pbkdf2-sha256";

    public const int SaltSizeBytes = 16;

    public const int HashSizeBytes = 32;

    /// <summary>Пароль длиннее — отказ без вычислений.</summary>
    public const int PasswordMaxLength = 128;

    private const int MaxSaltSizeBytes = 128;

    private const char Separator = '$';

    private readonly int _iterations;

    // Эталон: plaintext существует только в конструкторе и не хранится.
    private readonly int _referenceIterations;
    private readonly byte[] _referenceSalt;
    private readonly byte[] _referenceExpected;

    public Pbkdf2PasswordHasher(IOptions<AuthOptions> options)
        : this(options?.Value.Pbkdf2Iterations ?? throw new ArgumentNullException(nameof(options)))
    {
    }

    /// <summary>Конструктор для тестов и инструментов (сид-хеши).</summary>
    public Pbkdf2PasswordHasher(int iterations)
    {
        if (iterations is < 1 or > AuthOptions.MaxPbkdf2Iterations)
        {
            throw new ArgumentOutOfRangeException(
                nameof(iterations),
                "Auth:Pbkdf2Iterations должен быть от 1 до 10 000 000.");
        }

        _iterations = iterations;

        var reference = Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        if (!TryParse(reference, out _referenceIterations, out _referenceSalt, out _referenceExpected))
        {
            throw new InvalidOperationException("Эталонный хеш не разобран.");
        }
    }

    /// <inheritdoc/>
    public string Hash(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);

        var salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        var hash = Derive(password, salt, _iterations, HashSizeBytes);

        return string.Join(
            Separator,
            AlgorithmMarker,
            _iterations.ToString(CultureInfo.InvariantCulture),
            Convert.ToBase64String(salt),
            Convert.ToBase64String(hash));
    }

    /// <inheritdoc/>
    public bool Verify(string password, string? storedHash)
    {
        if (string.IsNullOrEmpty(password)
            || password.Length > PasswordMaxLength
            || string.IsNullOrWhiteSpace(storedHash)
            || !TryParse(storedHash, out var iterations, out var salt, out var expected))
        {
            return false;
        }

        var actual = Derive(password, salt, iterations, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <inheritdoc/>
    public bool VerifyReference(string password)
    {
        if (string.IsNullOrEmpty(password) || password.Length > PasswordMaxLength)
        {
            return false;
        }

        var actual = Derive(password, _referenceSalt, _referenceIterations, HashSizeBytes);
        return CryptographicOperations.FixedTimeEquals(actual, _referenceExpected);
    }

    private static bool TryParse(string stored, out int iterations, out byte[] salt, out byte[] expected)
    {
        iterations = 0;
        salt = [];
        expected = [];

        var parts = stored.Split(Separator);
        if (parts.Length != 4
            || !string.Equals(parts[0], AlgorithmMarker, StringComparison.Ordinal)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out iterations)
            || iterations is < 1 or > AuthOptions.MaxPbkdf2Iterations)
        {
            return false;
        }

        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expected = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return false;
        }

        return expected.Length == HashSizeBytes
               && salt.Length is >= SaltSizeBytes and <= MaxSaltSizeBytes;
    }

    private static byte[] Derive(string password, byte[] salt, int iterations, int length)
        => Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            length);
}
