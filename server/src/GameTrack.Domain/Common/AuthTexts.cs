namespace GameTrack.Domain.Common;

/// <summary>Единые тексты ответов аутентификации (одинаковы для бэка и фронта).</summary>
public static class AuthTexts
{
    public const string InvalidData = "Данные заполнены неверно";

    public const string Required = "Обязательное поле";

    public const string FullNameLength = "Имя должно содержать от 2 до 100 символов";

    public const string LoginLength = "Логин должен содержать от 3 до 50 символов";

    public const string LoginCharset = "Логин может содержать только латинские буквы, цифры и символы . _ -";

    public const string EmailFormat = "Введите корректный email";

    public const string PasswordLength = "Пароль должен содержать от 8 до 128 символов";

    public const string PasswordComposition = "Пароль должен содержать минимум одну букву и одну цифру";

    public const string PasswordMismatch = "Пароли не совпадают";

    public const string DuplicateLogin = "Пользователь с таким логином уже существует";

    public const string DuplicateEmail = "Пользователь с таким email уже существует";

    public const string InvalidCredentials = "Неверный логин или пароль";

    public const string Unauthorized = "Не авторизован";

    public const string Forbidden = "Доступ запрещён";

    public const string RateLimited = "Слишком много попыток. Повторите позже";
}
