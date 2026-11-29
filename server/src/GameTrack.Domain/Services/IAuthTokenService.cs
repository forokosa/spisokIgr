using GameTrack.Domain.Models;

namespace GameTrack.Domain.Services;

/// <summary>Выпуск и проверка access-JWT, создание непрозрачных refresh-токенов.</summary>
public interface IAuthTokenService
{
    string CreateAccessToken(UserAccount account);

    AccessTokenPayload? ValidateAccessToken(string? token);

    RefreshTokenGrant CreateRefreshToken();

    string HashRefreshToken(string token);
}
