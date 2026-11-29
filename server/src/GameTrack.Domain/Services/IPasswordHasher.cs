namespace GameTrack.Domain.Services;

/// <summary>
/// Хеширование и проверка паролей (PBKDF2). Пароль в открытом виде не хранится.
/// </summary>
public interface IPasswordHasher
{
    /// <summary>Хеширует пароль со свежей солью; результат хранится в accounts.password_hash.</summary>
    string Hash(string password);

    /// <summary>
    /// Проверяет пароль по сохранённой строке. Параметры (итерации, соль)
    /// читаются из самого хеша. Битый хеш или пароль длиннее 128 символов — false.
    /// </summary>
    bool Verify(string password, string? storedHash);

    /// <summary>
    /// Проверка против эталонного хеша для ветки «логин не найден»: стоит столько же,
    /// сколько обычная проверка, поэтому по времени ответа нельзя понять,
    /// существует ли аккаунт. Результат вызывающий отбрасывает.
    /// </summary>
    bool VerifyReference(string password);
}
