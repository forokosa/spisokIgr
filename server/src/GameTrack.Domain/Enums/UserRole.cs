namespace GameTrack.Domain.Enums;

/// <summary>
/// Роль учётной записи. В БД и JWT роль хранится в нижнем регистре,
/// чтобы значения не зависели от .NET-имён enum.
/// </summary>
public enum UserRole
{
    User = 0,
    Admin = 1
}

/// <summary>Преобразование роли в стабильные строки API/БД и обратно.</summary>
public static class UserRoleExtensions
{
    public const string UserValue = "user";

    public const string AdminValue = "admin";

    public static string ToApiValue(this UserRole role) => role switch
    {
        UserRole.User => UserValue,
        UserRole.Admin => AdminValue,
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Неизвестная роль пользователя.")
    };

    public static bool TryParse(string? value, out UserRole role)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case UserValue:
                role = UserRole.User;
                return true;
            case AdminValue:
                role = UserRole.Admin;
                return true;
            default:
                role = UserRole.User;
                return false;
        }
    }

    public static UserRole Parse(string? value)
        => TryParse(value, out var role)
            ? role
            : throw new ArgumentException("Роль должна быть 'user' или 'admin'.", nameof(value));
}
