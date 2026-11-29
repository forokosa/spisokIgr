namespace GameTrack.Domain.Common;

/// <summary>Доменная сущность не найдена (HTTP 404).</summary>
public sealed class NotFoundException : Exception
{
    public NotFoundException(string message) : base(message)
    {
    }
}

/// <summary>Нарушено уникальное бизнес-правило (HTTP 409).</summary>
public sealed class ConflictException : Exception
{
    public ConflictException(string message) : base(message)
    {
    }
}

/// <summary>Пользователь не прошёл аутентификацию (HTTP 401).</summary>
public sealed class UnauthorizedException : Exception
{
    public UnauthorizedException(string message) : base(message)
    {
    }
}

/// <summary>Пользователь аутентифицирован, но у него нет прав (HTTP 403).</summary>
public sealed class ForbiddenException : Exception
{
    public ForbiddenException(string message) : base(message)
    {
    }
}

/// <summary>
/// Ошибки полей формы (HTTP 400). Как в эталоне: все нарушения возвращаются
/// сразу, ключ — имя поля в camelCase, значение — тексты ошибок.
/// </summary>
public sealed class ValidationException : Exception
{
    public ValidationException(string message, IReadOnlyDictionary<string, string[]> errors)
        : base(message)
    {
        Errors = errors ?? throw new ArgumentNullException(nameof(errors));
    }

    public IReadOnlyDictionary<string, string[]> Errors { get; }
}
